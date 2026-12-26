#include "Relay.h"
#include "CertaelSubsystem.h"
#include "Engine/GameInstance.h"
#include "GameFramework/PlayerController.h"
#include "HttpModule.h"
#include "Interfaces/IHttpResponse.h"
#include "InputCoreTypes.h"
#include "Misc/Base64.h"
#include "Serialization/JsonSerializer.h"

IMPLEMENT_PRIMARY_GAME_MODULE(FDefaultGameModuleImpl, Relay, "Relay");

ARelayMode::ARelayMode()
{
    HUDClass = ARelayHUD::StaticClass();
    DefaultPawnClass = nullptr;
}

void ARelayHUD::BeginPlay()
{
    Super::BeginPlay();
    auto* Client = GetGameInstance()->GetSubsystem<UCertaelSubsystem>();
    const auto Key = Client->CreateSessionPublicKey();
    if (Key.Num() != 32) { Message = TEXT("Missing Certael runtime"); return; }
    Post(TEXT("join"), FString::Printf(TEXT("{\"key\":\"%s\"}"), *FBase64::Encode(Key)));
}

void ARelayHUD::Post(FString Route, FString Payload)
{
    bBusy = true;
    auto Request = FHttpModule::Get().CreateRequest();
    Request->SetURL(TEXT("http://127.0.0.1:5078/") + Route);
    Request->SetVerb(TEXT("POST"));
    Request->SetTimeout(5.f);
    Request->SetHeader(TEXT("Content-Type"), TEXT("application/json"));
    Request->SetContentAsString(Payload);
    Request->OnProcessRequestComplete().BindWeakLambda(this,
        [this, Route](FHttpRequestPtr, FHttpResponsePtr Response, bool bOk)
        {
            if (!bOk || !Response || Response->GetResponseCode() != 200)
            {
                Message = TEXT("Restart the host and both players");
                return;
            }
            Receive(Route, Response->GetContentAsString());
        });
    if (!Request->ProcessRequest()) Message = TEXT("Host unavailable");
}

void ARelayHUD::Receive(const FString& Route, const FString& Body)
{
    TSharedPtr<FJsonObject> Json;
    auto Reader = TJsonReaderFactory<>::Create(Body);
    if (!FJsonSerializer::Deserialize(Reader, Json) || !Json) { Message = TEXT("Invalid response"); return; }
    auto* Client = GetGameInstance()->GetSubsystem<UCertaelSubsystem>();
    if (Route == TEXT("join"))
    {
        const FString Id = Json->GetStringField(TEXT("ticket"));
        TArray<uint8> Bytes, Challenge;
        FGuid Guid;
        if (!FGuid::Parse(Id, Guid) || !FBase64::Decode(Json->GetStringField(TEXT("challenge")), Challenge)) return;
        // Canonical network-order UUID, independent of platform byte order.
        for (const uint32 Word : { Guid.A, Guid.B, Guid.C, Guid.D })
            for (int32 Shift = 24; Shift >= 0; Shift -= 8)
                Bytes.Add(static_cast<uint8>(Word >> Shift));
        auto Signed = Client->SignRedemption(Bytes, Challenge);
        Post(TEXT("start"), FString::Printf(TEXT("{\"ticket\":\"%s\",\"signature\":\"%s\"}"),
            *Guid.ToString(EGuidFormats::DigitsWithHyphens), *FBase64::Encode(Signed)));
        return;
    }
    if (Route == TEXT("start"))
    {
        FCertaelSessionBinding Binding;
        Binding.SessionId = Json->GetStringField(TEXT("session"));
        Binding.GameId = TEXT("arena");
        Binding.EnvironmentId = TEXT("dev");
        Binding.MatchId = TEXT("round");
        Binding.BuildId = TEXT("demo");
        Binding.ExpiresAtUnix = static_cast<int64>(Json->GetNumberField(TEXT("expires")));
        Binding.InitialSequence = 1;
        if (!FBase64::Decode(Json->GetStringField(TEXT("digest")), Binding.BindingDigest)
            || !Client->ActivateSession(Binding)) { Message = TEXT("Session failed"); return; }
        Token = Json->GetStringField(TEXT("token"));
        Message = TEXT("Collect crystals (*) or strike adjacent rivals. First to five wins.");
        bBusy = false;
        PlayTurn(0);
        return;
    }
    Board.Empty();
    for (int32 I = 0; I < 9; ++I)
        Board += I == Json->GetNumberField(TEXT("cell")) ? TEXT("[A] ") :
            I == Json->GetNumberField(TEXT("other")) ? TEXT("[B] ") :
            I == Json->GetNumberField(TEXT("gem")) ? TEXT("[*] ") : TEXT("[ ] ");
    Board += FString::Printf(TEXT("    Score %.0f   Coins %.0f   Shield %.0f"), Json->GetNumberField(TEXT("score")),
        Json->GetNumberField(TEXT("coins")), Json->GetNumberField(TEXT("shields")));
    FString Reason = Json->GetStringField(TEXT("reason"));
    if (Reason != TEXT("READY")) Message = Reason;
    FString Result = Json->GetStringField(TEXT("result"));
    if (!Result.IsEmpty()) Message = Result;
    bBusy = !Result.IsEmpty();
    Refresh = FPlatformTime::Seconds() + 0.35;
    OnBoardChanged(Board, Message);
}

void ARelayHUD::PlayTurn(int32 Command)
{
    if (bBusy || Command < 0 || Command > 4) return;
    FString Body = FString::Printf(TEXT("{\"token\":\"%s\""), *Token);
    if (Command)
    {
        auto* Client = GetGameInstance()->GetSubsystem<UCertaelSubsystem>();
        auto Action = Client->AuthorizeAction(TEXT("arena.turn"), TEXT("arena.Move.v1"), 1, {uint8(Command)});
        Body += FString::Printf(TEXT(",\"envelope\":\"%s\""), *FBase64::Encode(Action.Envelope));
    }
    Post(TEXT("play"), Body + TEXT("}"));
}

void ARelayHUD::DrawHUD()
{
    Super::DrawHUD();
    DrawText(TEXT("Relay    /    A D move     Space strike     E buy shield"), FLinearColor::White, 40, 60, nullptr, 1.5f);
    DrawText(Board, FLinearColor::Yellow, 40, 124, nullptr, 1.5f);
    DrawText(Message, FLinearColor::White, 40, 188);
    if (bBusy || !PlayerOwner) return;
    if (PlayerOwner->WasInputKeyJustPressed(EKeys::A)) PlayTurn(1);
    else if (PlayerOwner->WasInputKeyJustPressed(EKeys::D)) PlayTurn(2);
    else if (PlayerOwner->WasInputKeyJustPressed(EKeys::SpaceBar)) PlayTurn(3);
    else if (PlayerOwner->WasInputKeyJustPressed(EKeys::E)) PlayTurn(4);
    else if (FPlatformTime::Seconds() >= Refresh) PlayTurn(0);
}
