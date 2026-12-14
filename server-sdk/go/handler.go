package certael

import (
	"context"
	"crypto/subtle"
	"time"
)

// Outcome is the public result of one action.
type Outcome string

const (
	Accepted      Outcome = "accepted"
	Rejected      Outcome = "rejected"
	Indeterminate Outcome = "indeterminate"
)

// ActionResult is returned for every action. PublicReason is safe to show clients.
type ActionResult[R any] struct {
	Outcome      Outcome
	PublicReason string
	Response     R
	Revision     uint64
	ReplayDigest [32]byte
}

// Admission is the result of reserving an action ID and sequence.
type Admission int

const (
	Reserved Admission = iota
	Duplicate
	Replay
)

// AuthoritativeEvent is a canonical event committed with the action.
type AuthoritativeEvent struct {
	EventID       string
	EventType     string
	SchemaVersion uint32
	Payload       []byte
}

// Executed is what your trusted mutation produced. Event is the action's primary
// canonical event and feeds the replay digest.
type Executed[R any] struct {
	Response         R
	Event            AuthoritativeEvent
	AdditionalEvents []AuthoritativeEvent
}

// SessionStore loads server-owned session bindings.
type SessionStore interface {
	Find(ctx context.Context, sessionID string) (*SessionBinding, error)
}

// ChainHead identifies the last accepted signed envelope for a session.
type ChainHead struct {
	Sequence uint64
	Digest   [32]byte
}

// AdmissionStore must atomically compare the current head with expected (nil
// means absent), reserve the action ID, and save next. Return Replay on a
// mismatch. Never change either record on a duplicate or failed comparison.
type AdmissionStore interface {
	Reserve(ctx context.Context, sessionID, actionID string, expected *ChainHead, next ChainHead) (Admission, error)
}

// Transaction stages state, events, and result, and commits them together.
type Transaction[S any, R any] interface {
	State() S
	Revision() uint64
	StageEvent(ctx context.Context, event AuthoritativeEvent) error
	StageResult(ctx context.Context, actionID string, result ActionResult[R]) error
	// Commit returns the new revision.
	Commit(ctx context.Context) (uint64, error)
	Rollback(ctx context.Context)
}

// TransactionFactory begins one authoritative transaction for a session.
type TransactionFactory[S any, R any] interface {
	Begin(ctx context.Context, binding *SessionBinding) (Transaction[S, R], error)
}

// HandleOptions configures HandleAction.
type HandleOptions struct {
	Now                 func() time.Time
	MaximumPayloadBytes int
}

// HandleAction verifies, admits, executes, and atomically commits one action.
//
// Return an error from execute to abort; the transaction rolls back and the
// outcome is Indeterminate. Encode business rejections (for example "not enough
// gold") in your response type instead.
func HandleAction[S any, R any](
	ctx context.Context,
	envelope []byte,
	sessionID string,
	sessions SessionStore,
	admission AdmissionStore,
	transactions TransactionFactory[S, R],
	options HandleOptions,
	execute func(ctx context.Context, action *VerifiedAction, state S) (Executed[R], error),
) ActionResult[R] {
	reject := func(reason string) ActionResult[R] { return ActionResult[R]{Outcome: Rejected, PublicReason: reason} }
	indeterminate := ActionResult[R]{Outcome: Indeterminate, PublicReason: "INDETERMINATE"}
	now := time.Now
	if options.Now != nil {
		now = options.Now
	}
	maximum := options.MaximumPayloadBytes
	if maximum == 0 {
		maximum = MaximumPayloadBytes
	}

	binding, err := sessions.Find(ctx, sessionID)
	if err != nil {
		return indeterminate
	}
	if binding == nil {
		return reject("SESSION_NOT_FOUND")
	}
	if binding.SessionID != sessionID {
		return reject("INVALID_SESSION_BINDING")
	}
	if !binding.ExpiresAt.After(now()) {
		return reject("SESSION_EXPIRED")
	}
	expectedBinding := SessionBindingDigest(binding)
	if subtle.ConstantTimeCompare(expectedBinding[:], binding.BindingDigest[:]) != 1 {
		return reject("INVALID_SESSION_BINDING")
	}
	action, err := VerifyEnvelope(envelope, binding, maximum)
	if err != nil {
		return reject("INVALID_ACTION_PROOF")
	}
	if action.Sequence < binding.MinimumSequence || action.Sequence > binding.MaximumSequence {
		return reject("SEQUENCE_OUT_OF_RANGE")
	}
	var expected *ChainHead
	if action.Sequence == binding.MinimumSequence {
		if action.PreviousActionDigest != [32]byte{} {
			return reject("ACTION_CHAIN_MISMATCH")
		}
	} else {
		expected = &ChainHead{action.Sequence - 1, action.PreviousActionDigest}
	}
	next := ChainHead{action.Sequence, action.SignedDigest}
	switch reserved, err := admission.Reserve(ctx, binding.SessionID, action.ActionID, expected, next); {
	case err != nil:
		return indeterminate
	case reserved == Duplicate:
		return reject("DUPLICATE_ACTION")
	case reserved == Replay:
		return reject("REPLAY")
	case reserved != Reserved:
		return indeterminate
	}

	transaction, err := transactions.Begin(ctx, binding)
	if err != nil {
		return indeterminate
	}
	executed, err := execute(ctx, action, transaction.State())
	if err != nil || len(executed.AdditionalEvents) > 255 || transaction.Revision() == ^uint64(0) {
		transaction.Rollback(ctx)
		return indeterminate
	}
	expectedRevision := transaction.Revision() + 1
	accepted := ActionResult[R]{
		Outcome:      Accepted,
		PublicReason: "ACCEPTED",
		Response:     executed.Response,
		Revision:     expectedRevision,
		ReplayDigest: ReplayDigest(action.CanonicalEnvelope, executed.Event.Payload),
	}
	if err := transaction.StageEvent(ctx, executed.Event); err != nil {
		transaction.Rollback(ctx)
		return indeterminate
	}
	for _, event := range executed.AdditionalEvents {
		if err := transaction.StageEvent(ctx, event); err != nil {
			transaction.Rollback(ctx)
			return indeterminate
		}
	}
	if err := transaction.StageResult(ctx, action.ActionID, accepted); err != nil {
		transaction.Rollback(ctx)
		return indeterminate
	}
	revision, err := transaction.Commit(ctx)
	if err != nil || revision != expectedRevision {
		transaction.Rollback(ctx)
		return indeterminate
	}
	return accepted
}
