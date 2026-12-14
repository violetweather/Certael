#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "HAL/CriticalSection.h"
#include "CertaelReplicationComponent.generated.h"

/** Server-owned binding for one player, saved when your server redeemed the ticket. */
USTRUCT(BlueprintType)
struct FCertaelServerSession {
    GENERATED_BODY()
    UPROPERTY(BlueprintReadWrite, Category="Certael") FString SessionId;
    UPROPERTY(BlueprintReadWrite, Category="Certael") TArray<uint8> BindingDigest;
    UPROPERTY(BlueprintReadWrite, Category="Certael") TArray<uint8> EphemeralPublicKey;
    UPROPERTY(BlueprintReadWrite, Category="Certael") int32 ProtocolMinimum = 1;
    UPROPERTY(BlueprintReadWrite, Category="Certael") int32 ProtocolMaximum = 1;
    UPROPERTY(BlueprintReadWrite, Category="Certael") int64 MinimumSequence = 1;
    UPROPERTY(BlueprintReadWrite, Category="Certael") int64 MaximumSequence = MAX_int64;
    UPROPERTY(BlueprintReadWrite, Category="Certael") int64 ExpiresAtUnix = 0;
};

/** A verified, still untrusted request. Validate the payload against server state. */
USTRUCT(BlueprintType)
struct FCertaelVerifiedAction {
    GENERATED_BODY()
    UPROPERTY(BlueprintReadOnly, Category="Certael") FGuid ActionId;
    UPROPERTY(BlueprintReadOnly, Category="Certael") int64 Sequence = 0;
    UPROPERTY(BlueprintReadOnly, Category="Certael") FString ActionType;
    UPROPERTY(BlueprintReadOnly, Category="Certael") FString RequestSchema;
    UPROPERTY(BlueprintReadOnly, Category="Certael") int32 SchemaVersion = 0;
    UPROPERTY(BlueprintReadOnly, Category="Certael") TArray<uint8> Payload;
};

USTRUCT(BlueprintType)
struct FCertaelActionResponse {
    GENERATED_BODY()
    UPROPERTY(BlueprintReadWrite, Category="Certael") bool bAccepted = false;
    UPROPERTY(BlueprintReadWrite, Category="Certael") FString PublicReason;
    UPROPERTY(BlueprintReadWrite, Category="Certael") TArray<uint8> Payload;
};

DECLARE_DELEGATE_RetVal_TwoParams(FCertaelActionResponse, FCertaelServerActionHandler,
    APlayerController* /*Player*/, const FCertaelVerifiedAction& /*Action*/);
DECLARE_DYNAMIC_MULTICAST_DELEGATE_TwoParams(FCertaelServerActionVerifiedEvent,
    int64, RequestId, const FCertaelVerifiedAction&, Action);
DECLARE_DYNAMIC_MULTICAST_DELEGATE_TwoParams(FCertaelActionResultEvent,
    int64, RequestId, const FCertaelActionResponse&, Response);

/**
 * Carries Certael envelopes over Unreal replication. Add it to your PlayerController.
 *
 * Client: call SubmitAction with your intent; the component creates the envelope with the
 * game instance's Certael subsystem and sends it through a reliable server RPC.
 *
 * Server: set the player's session with SetServerSession after redemption. Each envelope is
 * verified with the native runtime, admitted once (strictly increasing sequence, no duplicate
 * action IDs), then passed to your C++ handler or the OnServerActionVerified event. The
 * outcome returns to the owning client through OnActionResult.
 *
 * Keep payloads under MaximumPayloadBytes (32 KiB by default) so RPC bunches stay small.
 */
UCLASS(ClassGroup=(Certael), meta=(BlueprintSpawnableComponent))
class CERTAEL_API UCertaelReplicationComponent : public UActorComponent {
    GENERATED_BODY()
public:
    UCertaelReplicationComponent();

    /** Client: wraps intent in a Certael envelope and sends it to the server. Returns the request ID, or 0. */
    UFUNCTION(BlueprintCallable, Category="Certael|Replication")
    int64 SubmitAction(const FString& ActionType, const FString& RequestSchema, int32 SchemaVersion,
        const TArray<uint8>& Payload);

    /** Server only: binds this player's redeemed session. */
    UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category="Certael|Replication")
    void SetServerSession(const FCertaelServerSession& Session);

    /** Server only: forgets the session and its admission history. */
    UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category="Certael|Replication")
    void ClearServerSession();

    /** Server only: answer a request delivered through OnServerActionVerified. */
    UFUNCTION(BlueprintCallable, BlueprintAuthorityOnly, Category="Certael|Replication")
    void RespondToAction(int64 RequestId, const FCertaelActionResponse& Response);

    /** Server only, C++: synchronous handler; when bound, Blueprint events are not used. */
    FCertaelServerActionHandler ServerActionHandler;

    UPROPERTY(BlueprintAssignable, Category="Certael|Replication")
    FCertaelServerActionVerifiedEvent OnServerActionVerified;

    UPROPERTY(BlueprintAssignable, Category="Certael|Replication")
    FCertaelActionResultEvent OnActionResult;

    UPROPERTY(EditDefaultsOnly, Category="Certael|Replication", meta=(ClampMin="1", ClampMax="65536"))
    int32 MaximumPayloadBytes = 32 * 1024;

protected:
    UFUNCTION(Server, Reliable, WithValidation)
    void ServerSubmitAction(int64 RequestId, const TArray<uint8>& Envelope);

    UFUNCTION(Client, Reliable)
    void ClientActionResult(int64 RequestId, const FCertaelActionResponse& Response);

private:
    bool VerifyEnvelope(const TArray<uint8>& Envelope, FCertaelVerifiedAction& Action, FString& PublicReason) const;
    APlayerController* OwningController() const;

    FCertaelServerSession ServerSession;
    bool bHasServerSession = false;
    int64 LastAdmittedSequence = 0;
    TSet<FGuid> RecentActionIds;
    TSet<int64> PendingRequests;
    int64 NextRequestId = 1;
};
