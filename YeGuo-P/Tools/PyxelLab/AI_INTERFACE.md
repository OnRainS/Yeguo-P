# AI 接入 YeGuo / Pyxel

这是本机代码绘图接口，不需要模型 API Key，也不绑定某一家 AI。网页聊天可通过已有 YeguoPowershell 调用下面的客户端。AI 负责写 Python、看 PNG、修改代码；YeGuo 负责执行、工作台显示和原生撤销。

## 打开接口

1. 启动 YeGuo → 素材制作 → 代码绘图 · Pyxel。
2. 点击「开启 AI 接口」。仅交给你信任的本机 AI 使用：Python 有当前用户的文件权限，并非安全沙箱。
3. 让 AI 阅读本文件，然后执行客户端。关闭面板、关闭接口或结束工作台会话都会停止接收任务；下次需要重新开启。

连接文件：`%LOCALAPPDATA%/YeGuo Dress Simulator/PyxelAI/connection.json`。每次开启使用独立随机目录，旧任务不在新会话执行。不监听网络端口，不自动上传图片。多个 YeGuo 实例默认发现最后开启接口的实例；也可保存连接文件副本并用 `--connection` 明确选择实例。

## 给 AI 的调用流程

客户端只需 Python 标准库。以下从源码根目录运行；正式输出中对应 `PyxelLab/ai_client.py`。

```powershell
$env:PYTHONUTF8='1'
python Tools/PyxelLab/ai_client.py state
python Tools/PyxelLab/ai_client.py render --script ./scene.py --fresh
# 读取 JSON 的 preview 路径，通过 AI 的图片读取工具查看预览；不要仅凭代码宣称画面正确。
# 从 render 响应复制 renderId：
python Tools/PyxelLab/ai_client.py apply --render-id <renderId>
```

第一轮用 `--fresh`，创建独立工程并保留当前作品。后续 render 不带 `--fresh`，会以本会话上一次代码生成的文档/图层/版本为目标；apply 更新同一图层。需要改变尺寸或帧数，重新使用 `--fresh`。

每次 render 不修改画布，返回透明 PNG 帧拼图（每行最多8帧，按从左到右、从上到下的时间顺序）、Width/Height/Frames/Duration、日志和 renderId。查看图片后再 apply。只保留最新成功预览供应用，应用成功即消费；过期或重复 apply 被拒绝，避免多建工程。失败的脚本不会覆盖上次成功预览。

state 返回原生界面状态（文档、尺寸、图层、帧、dirty、撤销记录等）及本会话生成目标。如果当前打开的是带 `.yeguo.json` 的 YeGuo 服装模板，还会返回 `templateContext`：部件类别、性别、240×250画布、可导出图层、区域映射和布局信息。它目前仅是上下文提示，`binding` 为 `context-only`；不能据此声称 render/apply 已经把像素写入官方服装区域。它不返回当前手绘画面的截图；preview 是本次代码输出。用户手绘或切换/删除目标后，旧版本 apply 会被拒绝。不要通过自动重试 --fresh 绕过冲突，应告诉用户并保留原作品。

普通动画目前不支持服装部位映射、试穿或动态入库。保存到 ASE 可继续手绘，整次生成支持一次撤销/重做。重启或重新打开 ASE 尚不自动续接生成目标。

## 绘图脚本契约

```python
SIZE = (32, 32)
FRAME_COUNT = 4
DURATION_MS = 120
PALETTE = [0x000000, 0x25334D, 0xD97C82, 0xFFFFFF]

def render(frame, image):
    image.cls(0)
    y = 7 + (0, 1, 0, -1)[frame]
    image.rect(9, y, 14, 17, 1)
    image.rect(10, y + 1, 12, 15, 2)
    image.line(12, y + 3, 19, y + 3, 3)
```

- 尺寸1..512，帧数1..64，时长10..65535毫秒；这四项必须为整数。
- 色表1..16个0xRRGGBB颜色，0号色始终透明。颜色参数使用色号，不直接传RGB。
- image 是实际 Pyxel Image，使用 pset/line/rect/rectb/elli/tri 等整数像素绘图方法。
- 不调用 pyxel.init、pyxel.run 或打开其他窗口；只实现纯后台 render。
- 脚本最长运行20秒；面板「停止」可取消并重启worker。异常返回 traceback；print 返回 log。
- 精确源代码快照存入工作坊 PyxelProjects，并随ASE图层用户数据关联。不要依靠外部脚本后来修改的内容重建旧结果。

## 文件协议 v1

connection.json 含 version、directory、pid、operations。客户端以 UUID小写32位命名，先写临时文件，再原子改名为 `<id>.request.json`。请求最大256KiB，source最大128KiB。服务串行认领为 `.processing`，回复原子写到 `<id>.response.json`。返回 version/ok，失败含error。

```json
{"version":1,"operation":"state"}
{"version":1,"operation":"render","source":"完整脚本内容","fresh":true}
{"version":1,"operation":"apply","renderId":"上一次成功预览的ID"}
```

apply的jobId使用请求ID，原生事务有重放保护。客户端超时后应读取原请求response确定结果，不要换新ID盲目重试。已认领任务不会自动重执行；应用关闭后未完成任务需要由调用方检查实际状态。连接目录保留请求、回复、脚本与预览用于排错，不自动清理或上传。

## 验证

`Tests/PyxelAiSmoke.py --output <输出目录> [--session <专属临时原生会话>]` 必须在可丢弃测试工作台开启AI接口后运行。会创建动画；带session时还会改名测试图层并保存ASE、验证冲突和20秒超时。不要对用户正在画的工程运行测试。
