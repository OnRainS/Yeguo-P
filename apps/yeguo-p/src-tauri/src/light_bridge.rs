//! Live local appearance bridge backed directly by the optional pure-Rust private bridge DLL.

use serde::{Deserialize, Serialize};
use tauri::{AppHandle, Emitter, Manager};

use crate::private_bridge::PrivateBridgeRuntime;

pub const BRIDGE_EVENT_TOPIC: &str = "light://bridge-event";

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct BridgeErrorDto {
    pub code: String,
    pub message: String,
    pub recoverable: bool,
}

#[derive(Debug, Clone, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct LightAppearanceStateDto {
    pub actor_id: i64,
    pub generation: u64,
    pub original_slots: [i32; 10],
    pub effective_slots: [i32; 10],
}

#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct LightBridgeSnapshotDto {
    pub connection_generation: u64,
    pub running: bool,
    pub can_apply_local_outfit: bool,
    pub actor_id: Option<i64>,
    pub actor_name: Option<String>,
    pub original_slots: Option<[i32; 10]>,
    pub effective_slots: Option<[i32; 10]>,
    pub last_error: Option<BridgeErrorDto>,
}

fn validate_slots(raw: &[i32]) -> Option<[i32; 10]> {
    let arr: [i32; 10] = raw.try_into().ok()?;
    if arr.iter().any(|x| *x < 0) {
        return None;
    }
    Some(arr)
}

fn snapshot_from_private_bridge(app: &AppHandle) -> LightBridgeSnapshotDto {
    if let Some(pb) = app.try_state::<PrivateBridgeRuntime>()
        && let Some(st) = pb.state()
    {
        return LightBridgeSnapshotDto {
            connection_generation: st.generation,
            running: st.running,
            can_apply_local_outfit: st.can_apply,
            actor_id: st.actor_id,
            actor_name: st.actor_name,
            original_slots: st.original_slots.as_deref().and_then(validate_slots),
            effective_slots: st.effective_slots.as_deref().and_then(validate_slots),
            last_error: None,
        };
    }

    LightBridgeSnapshotDto {
        connection_generation: 0,
        running: false,
        can_apply_local_outfit: false,
        actor_id: None,
        actor_name: None,
        original_slots: None,
        effective_slots: None,
        last_error: None,
    }
}

pub fn emit_bridge_snapshot(app: &AppHandle, snapshot: &LightBridgeSnapshotDto) {
    let _ = app.emit(BRIDGE_EVENT_TOPIC, snapshot);
}

#[tauri::command]
pub fn get_light_bridge_state(app: AppHandle) -> LightBridgeSnapshotDto {
    snapshot_from_private_bridge(&app)
}

#[tauri::command]
pub async fn light_bridge_read_appearance(
    app: AppHandle,
) -> Result<LightAppearanceStateDto, BridgeErrorDto> {
    tauri::async_runtime::spawn_blocking(move || {
        let pb = app
            .try_state::<PrivateBridgeRuntime>()
            .ok_or_else(|| BridgeErrorDto {
                code: "NO_PRIVATE_BRIDGE".to_owned(),
                message: "未加载本地试穿桥接组件".to_owned(),
                recoverable: true,
            })?;
        let st = pb.state().ok_or_else(|| BridgeErrorDto {
            code: "BRIDGE_UNAVAILABLE".to_owned(),
            message: "桥接服务未就绪".to_owned(),
            recoverable: true,
        })?;
        if !st.can_apply {
            return Err(BridgeErrorDto {
                code: "NOT_CONNECTED".to_owned(),
                message: "尚未进入游戏角色会话".to_owned(),
                recoverable: true,
            });
        }
        let actor_id = st.actor_id.ok_or_else(|| BridgeErrorDto {
            code: "UNKNOWN_ACTOR".to_owned(),
            message: "尚未绑定角色 ID".to_owned(),
            recoverable: true,
        })?;
        let original = st
            .original_slots
            .as_deref()
            .and_then(validate_slots)
            .ok_or_else(|| BridgeErrorDto {
                code: "MISSING_ORIGINAL".to_owned(),
                message: "尚未读取到角色原始穿搭".to_owned(),
                recoverable: true,
            })?;
        let effective = st
            .effective_slots
            .as_deref()
            .and_then(validate_slots)
            .unwrap_or(original);
        Ok(LightAppearanceStateDto {
            actor_id,
            generation: st.generation,
            original_slots: original,
            effective_slots: effective,
        })
    })
    .await
    .map_err(|e| BridgeErrorDto {
        code: "JOIN_ERROR".to_owned(),
        message: e.to_string(),
        recoverable: true,
    })?
}

#[tauri::command]
pub async fn light_bridge_apply_local_outfit(
    app: AppHandle,
    slots: Vec<i32>,
) -> Result<LightBridgeSnapshotDto, BridgeErrorDto> {
    tauri::async_runtime::spawn_blocking(move || {
        let pb = app
            .try_state::<PrivateBridgeRuntime>()
            .ok_or_else(|| BridgeErrorDto {
                code: "NO_PRIVATE_BRIDGE".to_owned(),
                message: "未加载本地试穿桥接组件".to_owned(),
                recoverable: true,
            })?;
        let st = pb.state().ok_or_else(|| BridgeErrorDto {
            code: "BRIDGE_UNAVAILABLE".to_owned(),
            message: "桥接服务未就绪".to_owned(),
            recoverable: true,
        })?;
        if !st.can_apply {
            return Err(BridgeErrorDto {
                code: "NOT_CONNECTED".to_owned(),
                message: "请先进入游戏后再应用穿搭".to_owned(),
                recoverable: true,
            });
        }
        let actor_id = st.actor_id.ok_or_else(|| BridgeErrorDto {
            code: "UNKNOWN_ACTOR".to_owned(),
            message: "尚未绑定角色 ID".to_owned(),
            recoverable: true,
        })?;
        let validated = validate_slots(&slots).ok_or_else(|| BridgeErrorDto {
            code: "INVALID_SLOTS".to_owned(),
            message: "本地试穿需要 10 个非负槽位 ID".to_owned(),
            recoverable: true,
        })?;
        pb.apply_local_outfit(actor_id, &validated)
            .map_err(|msg| BridgeErrorDto {
                code: "PRIVATE_BRIDGE_ERROR".to_owned(),
                message: msg,
                recoverable: true,
            })?;
        let snap = snapshot_from_private_bridge(&app);
        emit_bridge_snapshot(&app, &snap);
        Ok(snap)
    })
    .await
    .map_err(|e| BridgeErrorDto {
        code: "JOIN_ERROR".to_owned(),
        message: e.to_string(),
        recoverable: true,
    })?
}

#[tauri::command]
pub async fn light_bridge_restore_original(
    app: AppHandle,
) -> Result<LightBridgeSnapshotDto, BridgeErrorDto> {
    tauri::async_runtime::spawn_blocking(move || {
        let pb = app
            .try_state::<PrivateBridgeRuntime>()
            .ok_or_else(|| BridgeErrorDto {
                code: "NO_PRIVATE_BRIDGE".to_owned(),
                message: "未加载本地试穿桥接组件".to_owned(),
                recoverable: true,
            })?;
        let st = pb.state().ok_or_else(|| BridgeErrorDto {
            code: "BRIDGE_UNAVAILABLE".to_owned(),
            message: "桥接服务未就绪".to_owned(),
            recoverable: true,
        })?;
        if !st.can_apply {
            return Err(BridgeErrorDto {
                code: "NOT_CONNECTED".to_owned(),
                message: "请先进入游戏后再还原原貌".to_owned(),
                recoverable: true,
            });
        }
        let actor_id = st.actor_id.ok_or_else(|| BridgeErrorDto {
            code: "UNKNOWN_ACTOR".to_owned(),
            message: "尚未绑定角色 ID".to_owned(),
            recoverable: true,
        })?;
        pb.restore_original(actor_id).map_err(|msg| BridgeErrorDto {
            code: "PRIVATE_BRIDGE_ERROR".to_owned(),
            message: msg,
            recoverable: true,
        })?;
        let snap = snapshot_from_private_bridge(&app);
        emit_bridge_snapshot(&app, &snap);
        Ok(snap)
    })
    .await
    .map_err(|e| BridgeErrorDto {
        code: "JOIN_ERROR".to_owned(),
        message: e.to_string(),
        recoverable: true,
    })?
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn validate_slots_rejects_negative_or_wrong_len() {
        assert_eq!(validate_slots(&[0; 9]), None);
        assert_eq!(validate_slots(&[-1, 0, 0, 0, 0, 0, 0, 0, 0, 0]), None);
        assert_eq!(
            validate_slots(&[1, 2, 3, 4, 5, 6, 7, 8, 9, 10]),
            Some([1, 2, 3, 4, 5, 6, 7, 8, 9, 10])
        );
    }
}
