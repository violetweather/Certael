//! Authoritative game-server SDK for Certael.
//!
//! The client requests; the authoritative server decides and commits. This crate
//! verifies a client's canonical action envelope against the server-owned session
//! binding, enforces sequence and admission rules, and runs your trusted mutation
//! inside your transaction so the result and its events commit together.
//!
//! It deliberately has no HTTP or database dependency. Implement the store traits
//! over your database, and [`api::Transport`] over your HTTP client.

pub mod api;
mod binding;
mod handler;
mod verify;

pub use binding::{replay_digest, session_binding_digest, SessionBinding};
pub use handler::{
    handle_action, ActionOutcome, Admission, AdmissionStore, AuthoritativeEvent,
    AuthoritativeTransaction, ChainHead, ExecutedAction, HandleActionOptions, SessionStore,
    StoreError, TransactionFactory,
};
pub use verify::{
    verify_envelope, PreparedVerifier, VerifiedAction, VerifyError, MAXIMUM_PAYLOAD_BYTES,
};
