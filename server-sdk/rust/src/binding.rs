use sha2::{Digest, Sha256};

/// Server-owned session binding, loaded from your session store. Never accept any
/// of these fields from a client.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SessionBinding {
    pub tenant_id: String,
    pub game_id: String,
    pub environment_id: String,
    pub session_id: String,
    pub player_subject: String,
    pub server_id: String,
    pub match_id: String,
    pub build_id: String,
    pub protection_profile_id: String,
    pub signing_key_id: String,
    pub binding_digest: [u8; 32],
    pub ephemeral_public_key: [u8; 32],
    pub protocol_minimum: u32,
    pub protocol_maximum: u32,
    pub minimum_sequence: u64,
    pub maximum_sequence: u64,
    pub expires_at_unix: i64,
}

/// Recomputes the canonical binding digest: SHA-256 over each identity field as a
/// big-endian u64 length plus UTF-8 bytes, followed by the protocol range as two
/// big-endian u32 values. Matches the .NET and TypeScript SDKs byte for byte.
pub fn session_binding_digest(binding: &SessionBinding) -> [u8; 32] {
    let mut hash = Sha256::new();
    for value in [
        &binding.session_id,
        &binding.tenant_id,
        &binding.game_id,
        &binding.environment_id,
        &binding.player_subject,
        &binding.match_id,
        &binding.server_id,
        &binding.build_id,
        &binding.protection_profile_id,
        &binding.signing_key_id,
    ] {
        let bytes = value.as_bytes();
        hash.update((bytes.len() as u64).to_be_bytes());
        hash.update(bytes);
    }
    hash.update(binding.protocol_minimum.to_be_bytes());
    hash.update(binding.protocol_maximum.to_be_bytes());
    hash.finalize().into()
}

/// SHA-256 over each part as a big-endian u32 length plus bytes.
pub fn replay_digest(parts: &[&[u8]]) -> [u8; 32] {
    let mut hash = Sha256::new();
    for part in parts {
        let length = u32::try_from(part.len()).expect("replay digest part exceeds u32::MAX");
        hash.update(length.to_be_bytes());
        hash.update(part);
    }
    hash.finalize().into()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn binding() -> SessionBinding {
        SessionBinding {
            tenant_id: "studio".into(),
            game_id: "arena".into(),
            environment_id: "production".into(),
            session_id: "session-1".into(),
            player_subject: "player-1".into(),
            server_id: "server-1".into(),
            match_id: "match-1".into(),
            build_id: "build-1".into(),
            protection_profile_id: "competitive".into(),
            signing_key_id: "ticket-1".into(),
            binding_digest: [0; 32],
            ephemeral_public_key: [0; 32],
            protocol_minimum: 1,
            protocol_maximum: 1,
            minimum_sequence: 1,
            maximum_sequence: 1_000,
            expires_at_unix: 0,
        }
    }

    #[test]
    fn prepared_and_default_paths_apply_the_same_checks() {
        use crate::{verify_envelope, PreparedVerifier, VerifyError};
        let mut state = certael_core::SessionState::new();
        let mut b = binding();
        b.ephemeral_public_key = state.public_key();
        b.binding_digest = session_binding_digest(&b);
        state
            .activate(
                certael_core::SessionBinding {
                    session_id: b.session_id.clone(),
                    game_id: b.game_id.clone(),
                    environment_id: b.environment_id.clone(),
                    match_id: b.match_id.clone(),
                    build_id: b.build_id.clone(),
                    expires_at_unix: 100,
                    binding_digest: b.binding_digest,
                },
                0,
            )
            .unwrap();
        let prepared = PreparedVerifier::new(&b, 8).unwrap();
        let mut seq = certael_core::ActionSequencer::new(1);
        for size in [1, 8, 9] {
            let mut encoded = seq
                .authorize(&state, 1, "move", "game.Move", 1, 1, vec![1; size])
                .unwrap()
                .encode()
                .unwrap();
            let result = prepared.verify(&encoded);
            assert_eq!(result, verify_envelope(&encoded, &b, 8));
            assert_eq!(result.is_ok(), size <= 8);
            *encoded.last_mut().unwrap() ^= 1;
            assert_eq!(prepared.verify(&encoded), Err(VerifyError::InvalidProof));
        }
    }

    #[test]
    fn digest_changes_with_every_bound_field() {
        let base = session_binding_digest(&binding());
        let mut changed = binding();
        changed.build_id = "build-2".into();
        assert_ne!(base, session_binding_digest(&changed));
        let mut protocol = binding();
        protocol.protocol_maximum = 2;
        assert_ne!(base, session_binding_digest(&protocol));
    }

    #[test]
    fn length_prefix_prevents_field_shifting() {
        let mut left = binding();
        left.tenant_id = "ab".into();
        left.game_id = "c".into();
        let mut right = binding();
        right.tenant_id = "a".into();
        right.game_id = "bc".into();
        assert_ne!(
            session_binding_digest(&left),
            session_binding_digest(&right)
        );
    }

    #[test]
    fn replay_digest_is_length_delimited() {
        assert_ne!(replay_digest(&[b"ab", b"c"]), replay_digest(&[b"a", b"bc"]));
    }
}
