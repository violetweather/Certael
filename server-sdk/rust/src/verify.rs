use certael_core::{verify_action, ActionEnvelope, VerifiedSession};
use uuid::Uuid;

use crate::SessionBinding;

/// Upper bound for one action payload, matching the canonical codec.
pub const MAXIMUM_PAYLOAD_BYTES: usize = 64 * 1024;

#[derive(Debug, thiserror::Error, PartialEq, Eq)]
pub enum VerifyError {
    #[error("the trusted session binding is invalid")]
    InvalidBinding,
    #[error("the envelope size is invalid")]
    InvalidSize,
    #[error("the envelope is malformed, non-canonical, or bound to another session")]
    InvalidEnvelope,
    #[error("the possession proof is invalid")]
    InvalidProof,
}

/// A verified, still untrusted request. The signature proves possession of the
/// session key; it does not prove the request is fair. Validate `payload` against
/// server-owned state before mutating anything.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct VerifiedAction {
    pub action_id: Uuid,
    pub sequence: u64,
    pub action_type: String,
    pub request_schema: String,
    pub schema_version: u32,
    pub protocol_major: u32,
    pub client_monotonic_micros: i64,
    pub payload: Vec<u8>,
    pub previous_action_digest: [u8; 32],
    pub signed_digest: [u8; 32],
    pub canonical_envelope: Vec<u8>,
}

/// Strictly decodes and verifies one canonical action envelope.
pub fn verify_envelope(
    envelope: &[u8],
    binding: &SessionBinding,
    maximum_payload_bytes: usize,
) -> Result<VerifiedAction, VerifyError> {
    validate_binding(binding, maximum_payload_bytes)?;
    validate_size(envelope, maximum_payload_bytes)?;
    let verified = verify_action(envelope, &session(binding)).map_err(map_error)?;
    finish(verified, envelope, maximum_payload_bytes)
}

/// Optional immutable verification context for repeated calls on one live binding.
/// Drop this value when the binding changes. The store must still confirm the
/// session is active on every request, and admission still owns ordering.
pub struct PreparedVerifier<'a> {
    session: certael_core::PreparedSession<'a>,
    limit: usize,
}

impl<'a> PreparedVerifier<'a> {
    pub fn new(
        binding: &'a SessionBinding,
        maximum_payload_bytes: usize,
    ) -> Result<Self, VerifyError> {
        validate_binding(binding, maximum_payload_bytes)?;
        Ok(Self {
            session: session(binding).prepare().map_err(map_error)?,
            limit: maximum_payload_bytes,
        })
    }

    pub fn verify(&self, envelope: &[u8]) -> Result<VerifiedAction, VerifyError> {
        validate_size(envelope, self.limit)?;
        let verified = self.session.verify(envelope).map_err(map_error)?;
        finish(verified, envelope, self.limit)
    }
}

fn validate_binding(
    binding: &SessionBinding,
    maximum_payload_bytes: usize,
) -> Result<(), VerifyError> {
    if binding.protocol_minimum == 0
        || binding.protocol_maximum < binding.protocol_minimum
        || binding.maximum_sequence < binding.minimum_sequence
        || maximum_payload_bytes == 0
        || maximum_payload_bytes > MAXIMUM_PAYLOAD_BYTES
    {
        return Err(VerifyError::InvalidBinding);
    }
    Ok(())
}

fn validate_size(envelope: &[u8], maximum_payload_bytes: usize) -> Result<(), VerifyError> {
    if envelope.is_empty() || envelope.len() > maximum_payload_bytes + 2048 {
        return Err(VerifyError::InvalidSize);
    }
    Ok(())
}

fn session(binding: &SessionBinding) -> VerifiedSession<'_> {
    VerifiedSession {
        session_id: &binding.session_id,
        binding_digest: &binding.binding_digest,
        ephemeral_public_key: &binding.ephemeral_public_key,
        protocol_minimum: binding.protocol_minimum,
        protocol_maximum: binding.protocol_maximum,
    }
}

fn map_error(error: certael_core::CertaelError) -> VerifyError {
    match error {
        certael_core::CertaelError::Cryptography => VerifyError::InvalidProof,
        _ => VerifyError::InvalidEnvelope,
    }
}

fn finish(
    verified: certael_core::VerifiedAction,
    envelope: &[u8],
    maximum_payload_bytes: usize,
) -> Result<VerifiedAction, VerifyError> {
    let decoded: ActionEnvelope = verified.envelope;
    if decoded.payload.len() > maximum_payload_bytes {
        return Err(VerifyError::InvalidSize);
    }
    // Reject any encoding the canonical codec would not produce.
    match decoded.encode() {
        Ok(canonical) if canonical == envelope => {}
        _ => return Err(VerifyError::InvalidEnvelope),
    }
    Ok(VerifiedAction {
        action_id: decoded.action_id,
        sequence: decoded.sequence,
        action_type: decoded.action_type,
        request_schema: decoded.request_schema,
        schema_version: decoded.schema_version,
        protocol_major: decoded.protocol_major,
        client_monotonic_micros: decoded.client_monotonic_micros,
        payload: decoded.payload,
        previous_action_digest: decoded.previous_action_digest,
        signed_digest: verified.signed_digest,
        canonical_envelope: envelope.to_vec(),
    })
}
