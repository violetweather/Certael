#pragma once
#include "CoreMinimal.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/HUD.h"
#include "Relay.generated.h"

UCLASS()
class ARelayMode : public AGameModeBase
{
    GENERATED_BODY()
public:
    ARelayMode();
};

UCLASS(Blueprintable)
class ARelayHUD : public AHUD
{
    GENERATED_BODY()
public:
    virtual void BeginPlay() override;
    virtual void DrawHUD() override;
    UFUNCTION(BlueprintCallable, Category="Relay")
    void PlayTurn(int32 Command);
    UFUNCTION(BlueprintImplementableEvent, Category="Relay")
    void OnBoardChanged(const FString& BoardText, const FString& StatusText);
private:
    void Post(FString Route, FString Payload);
    void Receive(const FString& Route, const FString& Body);
    FString Token, Board, Message = TEXT("Joining Relay...");
    double Refresh = 0;
    bool bBusy = true;
};
