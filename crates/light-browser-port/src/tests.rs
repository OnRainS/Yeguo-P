use super::*;
#[test]
fn endpoint_routes_use_shared_authority() {
    for (c, endpoint) in [
        Channel::Official,
        Channel::Qq,
        Channel::C4399,
        Channel::C7k7k,
        Channel::C2144,
    ]
    .into_iter()
    .zip(viewport::ENDPOINTS)
    {
        assert_eq!(c.endpoint(), endpoint.2)
    }
}
#[test]
fn handler_permutations() {
    for n in 0..128u32 {
        let b = |i| n & (1u32 << i) != 0u32;
        let h = Handlers {
            bridge_present: b(0),
            bridge_cookie: b(1),
            presentation_cookie: b(2),
            bridge_resource: b(3),
            presentation_resource: b(4),
            bridge_response: b(5),
            presentation_response: b(6),
        };
        let x = select(h);
        assert_eq!(
            x.cookie,
            if b(0) && b(1) {
                Provider::Bridge
            } else if b(2) {
                Provider::Presentation
            } else {
                Provider::None
            }
        );
        assert_eq!(
            x.resource,
            if b(0) && b(3) {
                Provider::Bridge
            } else if b(4) {
                Provider::Presentation
            } else {
                Provider::None
            }
        );
        assert_eq!(
            x.response,
            if b(6) {
                Provider::Presentation
            } else if b(0) && b(5) {
                Provider::Bridge
            } else {
                Provider::None
            }
        );
    }
}
#[test]
fn protocol_strict() {
    let r = Request {
        version: 1,
        id: 1,
        command: Command::Start { host: Host::Ruffle },
    };
    let mut v = Vec::new();
    send_frame(&mut v, &r).unwrap();
    assert_eq!(
        read_frame::<_, Request>(&mut v.as_slice()).unwrap(),
        Some(r)
    );
    assert!(read_frame::<_, Request>(&mut &v[..v.len() - 1]).is_err());
    assert!(read_frame::<_, Request>(&mut &(MAX_FRAME + 1).to_le_bytes()[..]).is_err());
    let x=br#"{"version":1,"id":1,"command":{"type":"start","host":"ruffle","url":"https://outside.invalid"}}"#;
    assert!(serde_json::from_slice::<Request>(x).is_err());
}
#[test]
fn session_rules() {
    let root = std::env::temp_dir().join(Uuid::new_v4().to_string());
    fs::create_dir(&root).unwrap();
    let mut a = FixturePort::new(
        &root,
        FixtureUrl::from_bound_loopback("127.0.0.1:12345".parse().unwrap()).unwrap(),
    )
    .unwrap();
    let run = |a: &mut FixturePort, id, command| {
        a.execute(Request {
            version: 1,
            id,
            command,
        })
        .event
    };
    assert_eq!(
        run(
            &mut a,
            1,
            Command::Start {
                host: Host::LegacyCef84
            }
        ),
        Event::Rejected {
            code: ErrorCode::HostUnavailable
        }
    );
    let Event::SessionOpened {
        session, profile, ..
    } = run(&mut a, 2, Command::Start { host: Host::Ruffle })
    else {
        panic!()
    };
    assert!(profile.is_dir());
    assert_eq!(
        run(
            &mut a,
            3,
            Command::Navigate {
                session: "other".into(),
                target: Target::Fixture
            }
        ),
        Event::Rejected {
            code: ErrorCode::StaleSession
        }
    );
    assert_eq!(
        run(
            &mut a,
            4,
            Command::Navigate {
                session: session.clone(),
                target: Target::Channel(Channel::Official)
            }
        ),
        Event::Rejected {
            code: ErrorCode::LiveNotAuthorized
        }
    );
    assert!(matches!(
        run(
            &mut a,
            5,
            Command::Navigate {
                session: session.clone(),
                target: Target::Fixture
            }
        ),
        Event::NavigationPrepared { .. }
    ));
    assert_eq!(
        run(
            &mut a,
            6,
            Command::Close {
                session: session.clone()
            }
        ),
        Event::Closed {
            session: session.clone()
        }
    );
    let Event::SessionOpened {
        session: new,
        profile: p2,
        ..
    } = run(&mut a, 7, Command::Start { host: Host::Ruffle })
    else {
        panic!()
    };
    assert_ne!(session, new);
    assert_ne!(profile, p2);
    assert_eq!(
        run(&mut a, 8, Command::Close { session }),
        Event::Rejected {
            code: ErrorCode::StaleSession
        }
    );
    drop(a);
    fs::remove_dir_all(root).unwrap();
}
#[test]
fn fixture_url_rejects_external() {
    assert!(FixtureUrl::from_bound_loopback("8.8.8.8:80".parse().unwrap()).is_err());
    assert!(FixtureUrl::from_bound_loopback("127.0.0.1:0".parse().unwrap()).is_err());
}
