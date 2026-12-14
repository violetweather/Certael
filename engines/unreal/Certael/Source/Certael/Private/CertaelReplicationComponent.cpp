#include "CertaelReplicationComponent.h"

#include "CertaelSubsystem.h"
#include "Engine/GameInstance.h"
#include "Engine/World.h"
#include "GameFramework/PlayerController.h"
#include "Misc/DateTime.h"
#include "certael.h"

UCertaelReplicationComponent::UCertaelReplicationComponent()
{
    PrimaryComponentTick.bCanEverTick = false;
    SetIsReplicatedByDefault(true);
}

APlayerController* UCertaelReplicationComponent::OwningController() const
{
    return Cast<APlayerController>(GetOwner());
}

int64 UCertaelReplicationComponent::SubmitAction(const FString& ActionType, const FString& RequestSchema,
    int32 SchemaVersion, const TArray<uint8>& Payload)
{
    if (Payload.Num() > MaximumPayloadBytes) return 0;
    UWorld* World = GetWorld();
    UGameInstance* GameInstance = World != nullptr ? World->GetGameInstance() : nullptr;
    UCertaelSubsystem* Certael = GameInstance != nullptr ? GameInstance->GetSubsystem<UCertaelSubsystem>() : nullptr;
    if (Certael == nullptr) return 0;
    FCertaelAuthorizedAction Authorized;
    FCertaelOperationResult Result;
    if (!Certael->TryAuthorizeAction(ActionType, RequestSchema, SchemaVersion, Payload, Authorized, Result))
        return 0;
    const int64 RequestId = NextRequestId++;
    ServerSubmitAction(RequestId, Authorized.Envelope);
    return RequestId;
}

void UCertaelReplicationComponent::SetServerSession(const FCertaelServerSession& Session)
{
    if (GetOwnerRole() != ROLE_Authority) return;
    ServerSession = Session;
    bHasServerSession = true;
    LastAdmittedSequence = 0;
    RecentActionIds.Reset();
    PendingRequests.Reset();
}

void UCertaelReplicationComponent::ClearServerSession()
{
    if (GetOwnerRole() != ROLE_Authority) return;
    ServerSession = FCertaelServerSession();
    bHasServerSession = false;
    LastAdmittedSequence = 0;
    RecentActionIds.Reset();
    PendingRequests.Reset();
}

bool UCertaelReplicationComponent::ServerSubmitAction_Validate(int64 RequestId, const TArray<uint8>& Envelope)
{
    // Oversized or empty envelopes indicate a broken or hostile client: disconnect.
    return RequestId > 0 && Envelope.Num() > 0 && Envelope.Num() <= MaximumPayloadBytes + 2048;
}

void UCertaelReplicationComponent::ServerSubmitAction_Implementation(int64 RequestId, const TArray<uint8>& Envelope)
{
    FCertaelActionResponse Response;
    FCertaelVerifiedAction Action;
    FString Reason;
    if (!bHasServerSession)
    {
        Response.PublicReason = TEXT("SESSION_NOT_FOUND");
        ClientActionResult(RequestId, Response);
        return;
    }
    if (!VerifyEnvelope(Envelope, Action, Reason))
    {
        Response.PublicReason = Reason;
        ClientActionResult(RequestId, Response);
        return;
    }
    if (RecentActionIds.Contains(Action.ActionId))
    {
        Response.PublicReason = TEXT("DUPLICATE_ACTION");
        ClientActionResult(RequestId, Response);
        return;
    }
    if (Action.Sequence <= LastAdmittedSequence)
    {
        Response.PublicReason = TEXT("REPLAY");
        ClientActionResult(RequestId, Response);
        return;
    }
    LastAdmittedSequence = Action.Sequence;
    RecentActionIds.Add(Action.ActionId);
    if (RecentActionIds.Num() > 4096) RecentActionIds.Reset();

    if (ServerActionHandler.IsBound())
    {
        ClientActionResult(RequestId, ServerActionHandler.Execute(OwningController(), Action));
        return;
    }
    if (OnServerActionVerified.IsBound())
    {
        PendingRequests.Add(RequestId);
        OnServerActionVerified.Broadcast(RequestId, Action);
        return;
    }
    Response.PublicReason = TEXT("NO_SERVER_HANDLER");
    ClientActionResult(RequestId, Response);
}

void UCertaelReplicationComponent::RespondToAction(int64 RequestId, const FCertaelActionResponse& Response)
{
    if (GetOwnerRole() != ROLE_Authority || PendingRequests.Remove(RequestId) == 0) return;
    ClientActionResult(RequestId, Response);
}

void UCertaelReplicationComponent::ClientActionResult_Implementation(int64 RequestId,
    const FCertaelActionResponse& Response)
{
    OnActionResult.Broadcast(RequestId, Response);
}

bool UCertaelReplicationComponent::VerifyEnvelope(const TArray<uint8>& Envelope, FCertaelVerifiedAction& Action,
    FString& PublicReason) const
{
    if (ServerSession.BindingDigest.Num() != 32 || ServerSession.EphemeralPublicKey.Num() != 32
        || ServerSession.SessionId.IsEmpty() || ServerSession.ProtocolMinimum < 1
        || ServerSession.ProtocolMaximum < ServerSession.ProtocolMinimum)
    {
        PublicReason = TEXT("INVALID_SESSION_BINDING");
        return false;
    }
    if (ServerSession.ExpiresAtUnix <= FDateTime::UtcNow().ToUnixTimestamp())
    {
        PublicReason = TEXT("SESSION_EXPIRED");
        return false;
    }
    const FTCHARToUTF8 SessionId(*ServerSession.SessionId);
    certael_verified_session_v1 Session{};
    Session.struct_size = sizeof(Session);
    Session.abi_version = CERTAEL_ABI_VERSION_1;
    Session.expected_session_id = { SessionId.Get(), static_cast<size_t>(SessionId.Length()) };
    Session.expected_binding_digest = { ServerSession.BindingDigest.GetData(), 32 };
    Session.ephemeral_public_key = { ServerSession.EphemeralPublicKey.GetData(), 32 };
    Session.protocol_minimum = static_cast<uint32_t>(ServerSession.ProtocolMinimum);
    Session.protocol_maximum = static_cast<uint32_t>(ServerSession.ProtocolMaximum);

    certael_verified_action_v1 Result{};
    Result.struct_size = sizeof(Result);
    Result.abi_version = CERTAEL_ABI_VERSION_1;
    TArray<uint8> Payload;
    Payload.SetNumUninitialized(MaximumPayloadBytes);
    const certael_result Status = certael_server_verify_action_v1(&Session, Envelope.GetData(),
        static_cast<size_t>(Envelope.Num()), Payload.GetData(), static_cast<size_t>(Payload.Num()), &Result);
    if (Status != CERTAEL_OK)
    {
        PublicReason = TEXT("INVALID_ACTION_PROOF");
        return false;
    }
    const int64 Sequence = static_cast<int64>(Result.sequence);
    if (Result.sequence > static_cast<uint64_t>(MAX_int64) || Sequence < ServerSession.MinimumSequence
        || Sequence > ServerSession.MaximumSequence)
    {
        PublicReason = TEXT("SEQUENCE_OUT_OF_RANGE");
        return false;
    }
    Payload.SetNum(static_cast<int32>(Result.payload_length));
    Action.Payload = MoveTemp(Payload);
    Action.Sequence = Sequence;
    Action.SchemaVersion = static_cast<int32>(Result.schema_version);
    Action.ActionType = FString(static_cast<int32>(Result.action_type_length),
        UTF8_TO_TCHAR(Result.action_type));
    Action.RequestSchema = FString(static_cast<int32>(Result.request_schema_length),
        UTF8_TO_TCHAR(Result.request_schema));
    const uint8* Id = Result.action_id;
    Action.ActionId = FGuid(
        (uint32(Id[0]) << 24) | (uint32(Id[1]) << 16) | (uint32(Id[2]) << 8) | uint32(Id[3]),
        (uint32(Id[4]) << 24) | (uint32(Id[5]) << 16) | (uint32(Id[6]) << 8) | uint32(Id[7]),
        (uint32(Id[8]) << 24) | (uint32(Id[9]) << 16) | (uint32(Id[10]) << 8) | uint32(Id[11]),
        (uint32(Id[12]) << 24) | (uint32(Id[13]) << 16) | (uint32(Id[14]) << 8) | uint32(Id[15]));
    PublicReason = TEXT("VERIFIED");
    return true;
}
