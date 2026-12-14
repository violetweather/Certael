use std::future::Future;
use std::ops::AsyncFnOnce;

use uuid::Uuid;

use crate::{
    replay_digest, session_binding_digest, verify_envelope, SessionBinding, VerifiedAction,
};

/// Error from one of your stores. Any store error during the transaction makes the
/// outcome `Indeterminate`; Certael never guesses whether a mutation happened.
#[derive(Debug, thiserror::Error)]
#[error("{0}")]
pub struct StoreError(pub String);

#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ActionOutcome<T> {
    Accepted {
        response: T,
        revision: u64,
        replay_digest: [u8; 32],
    },
    Rejected {
        public_reason: &'static str,
    },
    Indeterminate,
}

impl<T> ActionOutcome<T> {
    pub fn public_reason(&self) -> &'static str {
        match self {
            Self::Accepted { .. } => "ACCEPTED",
            Self::Rejected { public_reason } => public_reason,
            Self::Indeterminate => "INDETERMINATE",
        }
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Admission {
    Reserved,
    Duplicate,
    Replay,
}

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct AuthoritativeEvent {
    pub event_id: Uuid,
    pub event_type: String,
    pub schema_version: u32,
    pub payload: Vec<u8>,
}

/// What your trusted mutation produced. The first event is the action's primary
/// canonical event and feeds the replay digest.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ExecutedAction<R> {
    pub response: R,
    pub event: AuthoritativeEvent,
    pub additional_events: Vec<AuthoritativeEvent>,
}

pub trait SessionStore {
    fn find(
        &self,
        session_id: &str,
    ) -> impl Future<Output = Result<Option<SessionBinding>, StoreError>> + Send;
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ChainHead {
    pub sequence: u64,
    pub digest: [u8; 32],
}

impl ChainHead {
    fn predecessor(
        initial: u64,
        sequence: u64,
        digest: [u8; 32],
    ) -> Result<Option<Self>, &'static str> {
        if sequence == initial {
            return if digest == [0; 32] {
                Ok(None)
            } else {
                Err("ACTION_CHAIN_MISMATCH")
            };
        }
        if sequence < initial {
            return Err("SEQUENCE_OUT_OF_RANGE");
        }
        Ok(Some(Self {
            sequence: sequence - 1,
            digest,
        }))
    }
}

/// Compare the head with expected (None for absent), reserve the action ID and
/// save next atomically. Return Replay on mismatch without changing either record.
pub trait AdmissionStore {
    fn reserve(
        &self,
        session_id: &str,
        action_id: Uuid,
        expected: Option<ChainHead>,
        next: ChainHead,
    ) -> impl Future<Output = Result<Admission, StoreError>> + Send;
}

pub trait AuthoritativeTransaction<S, R> {
    fn state(&self) -> &S;
    fn revision(&self) -> u64;
    fn stage_event(
        &mut self,
        event: &AuthoritativeEvent,
    ) -> impl Future<Output = Result<(), StoreError>> + Send;
    fn stage_result(
        &mut self,
        action_id: Uuid,
        outcome: &ActionOutcome<R>,
    ) -> impl Future<Output = Result<(), StoreError>> + Send;
    /// Commits state, result, and events together and returns the new revision.
    fn commit(&mut self) -> impl Future<Output = Result<u64, StoreError>> + Send;
    fn rollback(&mut self) -> impl Future<Output = ()> + Send;
}

pub trait TransactionFactory<S, R> {
    type Transaction: AuthoritativeTransaction<S, R> + Send;
    fn begin(
        &self,
        binding: &SessionBinding,
    ) -> impl Future<Output = Result<Self::Transaction, StoreError>> + Send;
}

pub struct HandleActionOptions {
    pub now_unix: i64,
    pub maximum_payload_bytes: usize,
}

impl Default for HandleActionOptions {
    fn default() -> Self {
        Self {
            now_unix: std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .map(|value| value.as_secs() as i64)
                .unwrap_or(i64::MAX),
            maximum_payload_bytes: crate::MAXIMUM_PAYLOAD_BYTES,
        }
    }
}

/// Verifies, admits, executes, and atomically commits one action.
///
/// `execute` receives the verified request and the transaction's trusted state.
/// Return `Err` to abort; the transaction rolls back and the outcome is
/// `Indeterminate`. Encode business rejections (for example "not enough gold")
/// in your response type instead.
#[allow(clippy::too_many_arguments)]
pub async fn handle_action<S, R, E, Sessions, Admissions, Transactions, Execute>(
    envelope: &[u8],
    session_id: &str,
    sessions: &Sessions,
    admission: &Admissions,
    transactions: &Transactions,
    options: HandleActionOptions,
    execute: Execute,
) -> ActionOutcome<R>
where
    R: Clone,
    Sessions: SessionStore,
    Admissions: AdmissionStore,
    Transactions: TransactionFactory<S, R>,
    Execute: AsyncFnOnce(&VerifiedAction, &S) -> Result<ExecutedAction<R>, E>,
{
    let binding = match sessions.find(session_id).await {
        Ok(Some(binding)) => binding,
        Ok(None) => {
            return ActionOutcome::Rejected {
                public_reason: "SESSION_NOT_FOUND",
            }
        }
        Err(_) => return ActionOutcome::Indeterminate,
    };
    if binding.session_id != session_id {
        return ActionOutcome::Rejected {
            public_reason: "INVALID_SESSION_BINDING",
        };
    }
    if binding.expires_at_unix <= options.now_unix {
        return ActionOutcome::Rejected {
            public_reason: "SESSION_EXPIRED",
        };
    }
    if !constant_time_eq(&session_binding_digest(&binding), &binding.binding_digest) {
        return ActionOutcome::Rejected {
            public_reason: "INVALID_SESSION_BINDING",
        };
    }
    let action = match verify_envelope(envelope, &binding, options.maximum_payload_bytes) {
        Ok(action) => action,
        Err(_) => {
            return ActionOutcome::Rejected {
                public_reason: "INVALID_ACTION_PROOF",
            }
        }
    };
    if action.sequence < binding.minimum_sequence || action.sequence > binding.maximum_sequence {
        return ActionOutcome::Rejected {
            public_reason: "SEQUENCE_OUT_OF_RANGE",
        };
    }
    let expected = match ChainHead::predecessor(
        binding.minimum_sequence,
        action.sequence,
        action.previous_action_digest,
    ) {
        Ok(head) => head,
        Err(public_reason) => return ActionOutcome::Rejected { public_reason },
    };
    let next = ChainHead {
        sequence: action.sequence,
        digest: action.signed_digest,
    };
    match admission
        .reserve(&binding.session_id, action.action_id, expected, next)
        .await
    {
        Ok(Admission::Reserved) => {}
        Ok(Admission::Duplicate) => {
            return ActionOutcome::Rejected {
                public_reason: "DUPLICATE_ACTION",
            }
        }
        Ok(Admission::Replay) => {
            return ActionOutcome::Rejected {
                public_reason: "REPLAY",
            }
        }
        Err(_) => return ActionOutcome::Indeterminate,
    }
    let mut transaction = match transactions.begin(&binding).await {
        Ok(transaction) => transaction,
        Err(_) => return ActionOutcome::Indeterminate,
    };
    let executed = match execute(&action, transaction.state()).await {
        Ok(executed) if executed.additional_events.len() <= 255 => executed,
        _ => {
            transaction.rollback().await;
            return ActionOutcome::Indeterminate;
        }
    };
    let expected_revision = match transaction.revision().checked_add(1) {
        Some(value) => value,
        None => {
            transaction.rollback().await;
            return ActionOutcome::Indeterminate;
        }
    };
    let accepted = ActionOutcome::Accepted {
        response: executed.response.clone(),
        revision: expected_revision,
        replay_digest: replay_digest(&[&action.canonical_envelope, &executed.event.payload]),
    };
    let committed = async {
        transaction.stage_event(&executed.event).await?;
        for event in &executed.additional_events {
            transaction.stage_event(event).await?;
        }
        transaction
            .stage_result(action.action_id, &accepted)
            .await?;
        transaction.commit().await
    }
    .await;
    match committed {
        Ok(revision) if revision == expected_revision => accepted,
        _ => {
            transaction.rollback().await;
            ActionOutcome::Indeterminate
        }
    }
}

fn constant_time_eq(left: &[u8; 32], right: &[u8; 32]) -> bool {
    left.iter()
        .zip(right)
        .fold(0u8, |difference, (a, b)| difference | (a ^ b))
        == 0
}

#[cfg(test)]
mod chain_tests {
    use super::ChainHead;
    #[test]
    fn first_and_following_actions_require_exact_predecessors() {
        assert_eq!(ChainHead::predecessor(9, 9, [0; 32]), Ok(None));
        assert!(ChainHead::predecessor(9, 9, [1; 32]).is_err());
        assert!(ChainHead::predecessor(9, 0, [0; 32]).is_err());
        assert_eq!(
            ChainHead::predecessor(9, u64::MAX, [7; 32]),
            Ok(Some(ChainHead {
                sequence: u64::MAX - 1,
                digest: [7; 32],
            }))
        );
    }
}
