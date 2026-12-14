//! Typed Certael control-plane requests. Bring your own HTTP client: implement
//! [`Transport`] once (for example with `reqwest`, rustls client certificates, and
//! `serde_json`) and call the helpers below. Byte fields are base64 strings, as the
//! Core API expects.

use std::future::Future;

use serde::{de::DeserializeOwned, Deserialize, Serialize};

/// Minimal HTTP surface Certael needs. The transport must use HTTPS with the
/// workload client certificate, attach the certificate-bound bearer token, refuse
/// redirects, and bound response sizes.
pub trait Transport {
    type Error;

    fn post_json<B, T>(
        &self,
        path: &str,
        body: &B,
    ) -> impl Future<Output = Result<T, Self::Error>> + Send
    where
        B: Serialize + Sync,
        T: DeserializeOwned;

    /// POST with an empty-response contract (204 No Content).
    fn post_json_empty<B>(
        &self,
        path: &str,
        body: &B,
    ) -> impl Future<Output = Result<(), Self::Error>> + Send
    where
        B: Serialize + Sync;

    fn post_protobuf(
        &self,
        path: &str,
        body: &[u8],
    ) -> impl Future<Output = Result<Vec<u8>, Self::Error>> + Send;
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct IssueTicketRequest {
    pub tenant_id: String,
    pub game_id: String,
    pub environment_id: String,
    pub player_subject: String,
    pub match_id: String,
    pub server_id: String,
    pub build_id: String,
    pub protection_profile: String,
    /// Base64 of the client's 32-byte ephemeral public key.
    pub ephemeral_public_key: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct SignedBootstrapTicket {
    pub claims: String,
    pub signature: String,
    pub key_id: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct RedeemSessionRequest {
    pub ticket: SignedBootstrapTicket,
    pub ephemeral_public_key: String,
    pub challenge: String,
    pub possession_signature: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct ActiveSession {
    pub session_id: String,
    pub game_id: String,
    pub environment_id: String,
    pub player_subject: String,
    pub match_id: String,
    pub server_id: String,
    pub build_id: String,
    pub expires_at: String,
    pub initial_sequence: u64,
    pub binding_digest: String,
    pub protocol_minimum: u32,
    pub protocol_maximum: u32,
    pub protection_profile_id: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct SessionOperation {
    pub tenant_id: String,
    pub environment_id: String,
    pub authoritative_server_id: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct SessionRevocation {
    pub tenant_id: String,
    pub environment_id: String,
    pub authoritative_server_id: String,
    pub reason: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct RenewedSession {
    pub session_id: String,
    pub expires_at: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct PlayerReportRequest {
    pub tenant_id: String,
    pub game_id: String,
    pub environment_id: String,
    pub reported_subject: String,
    pub reporter_subject: String,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub match_id: Option<String>,
    pub category: String,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub description: Option<String>,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub struct PlayerReportReceipt {
    pub report_id: String,
    pub duplicate: bool,
    pub escalated: bool,
    pub case_id: Option<String>,
}

/// Typed helpers over a [`Transport`].
pub struct CertaelApi<T> {
    transport: T,
}

impl<T: Transport + Sync> CertaelApi<T> {
    pub fn new(transport: T) -> Self {
        Self { transport }
    }

    pub async fn issue_ticket(
        &self,
        request: &IssueTicketRequest,
    ) -> Result<SignedBootstrapTicket, T::Error> {
        self.transport
            .post_json("/v1/sessions/tickets", request)
            .await
    }

    pub async fn redeem_session(
        &self,
        request: &RedeemSessionRequest,
    ) -> Result<ActiveSession, T::Error> {
        self.transport
            .post_json("/v1/sessions/redeem", request)
            .await
    }

    pub async fn renew_session(
        &self,
        session_id: &str,
        request: &SessionOperation,
    ) -> Result<RenewedSession, T::Error> {
        self.transport
            .post_json(
                &format!("/v1/sessions/{}/renew", segment(session_id)),
                request,
            )
            .await
    }

    pub async fn revoke_session(
        &self,
        session_id: &str,
        request: &SessionRevocation,
    ) -> Result<(), T::Error> {
        self.transport
            .post_json_empty(
                &format!("/v1/sessions/{}/revoke", segment(session_id)),
                request,
            )
            .await
    }

    pub async fn submit_player_report(
        &self,
        request: &PlayerReportRequest,
    ) -> Result<PlayerReportReceipt, T::Error> {
        self.transport
            .post_json("/v1/player-reports", request)
            .await
    }

    /// Agent launch request/response (canonical protobuf, 64 KiB maximum).
    pub async fn create_agent_session(&self, body: &[u8]) -> Result<Vec<u8>, T::Error> {
        self.transport
            .post_protobuf("/v1/agent/sessions", body)
            .await
    }

    pub async fn exchange_agent_challenge(
        &self,
        agent_session_id: &str,
        body: &[u8],
    ) -> Result<Vec<u8>, T::Error> {
        self.transport
            .post_protobuf(
                &format!("/v1/agent/sessions/{}/challenge", segment(agent_session_id)),
                body,
            )
            .await
    }

    pub async fn submit_agent_report(
        &self,
        agent_session_id: &str,
        body: &[u8],
    ) -> Result<Vec<u8>, T::Error> {
        self.transport
            .post_protobuf(
                &format!("/v1/agent/sessions/{}/reports", segment(agent_session_id)),
                body,
            )
            .await
    }

    pub async fn agent_health(
        &self,
        agent_session_id: &str,
        body: &[u8],
    ) -> Result<Vec<u8>, T::Error> {
        self.transport
            .post_protobuf(
                &format!("/v1/agent/sessions/{}/health", segment(agent_session_id)),
                body,
            )
            .await
    }

    pub async fn revoke_agent_session(
        &self,
        agent_session_id: &str,
        body: &[u8],
    ) -> Result<Vec<u8>, T::Error> {
        self.transport
            .post_protobuf(
                &format!("/v1/agent/sessions/{}/revoke", segment(agent_session_id)),
                body,
            )
            .await
    }
}

/// Percent-encodes one path segment and rejects separators.
fn segment(value: &str) -> String {
    assert!(
        !value.is_empty() && value.len() <= 256 && !value.contains(['/', '\\']),
        "Certael API identifier is invalid"
    );
    let mut encoded = String::with_capacity(value.len());
    for byte in value.bytes() {
        if byte.is_ascii_alphanumeric() || matches!(byte, b'-' | b'.' | b'_' | b'~' | b':') {
            encoded.push(byte as char);
        } else {
            encoded.push_str(&format!("%{byte:02X}"));
        }
    }
    encoded
}

#[cfg(test)]
mod tests {
    use super::segment;

    #[test]
    fn segments_are_encoded() {
        assert_eq!(segment("abc-1"), "abc-1");
        assert_eq!(segment("a b"), "a%20b");
    }

    #[test]
    #[should_panic]
    fn separators_are_rejected() {
        segment("a/b");
    }
}
