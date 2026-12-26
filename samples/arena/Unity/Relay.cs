using System;
using System.Collections;
using System.Text;
using Certael.Unity;
using UnityEngine;
using UnityEngine.Networking;

// Standalone demo only. Never add this bootstrap to a shipped game.
public sealed class Relay : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap() => new GameObject("Relay").AddComponent<Relay>();

    [Serializable] private class Offer { public string ticket = "", challenge = ""; }
    [Serializable] private class Binding { public string token = "", session = "", digest = ""; public long expires = 0; }
    [Serializable] private class State
    {
        public string reason = "", result = "";
        public int cell = 0, other = -1, gem = 4, score = 0, coins = 0, shields = 0, joined = 0;
    }

    private CertaelClient client;
    private string token, reply, message = "Joining Relay…";
    private bool busy = true;
    private State view;
    private float refresh;

    private IEnumerator Post(string route, string json)
    {
        reply = null;
        using var request = new UnityWebRequest("http://127.0.0.1:5078/" + route, "POST");
        request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        request.downloadHandler = new DownloadHandlerBuffer();
        request.SetRequestHeader("Content-Type", "application/json");
        request.timeout = 5;
        request.redirectLimit = 0;
        yield return request.SendWebRequest();
        if (request.responseCode == 200 && request.result == UnityWebRequest.Result.Success)
            reply = request.downloadHandler.text;
        else message = "Match unavailable. Restart the host and players.";
    }

    private IEnumerator Start()
    {
        client = new CertaelClient();
        string key = Convert.ToBase64String(client.CreateSessionPublicKey());
        yield return Post("join", "{\"key\":\"" + key + "\"}");
        if (reply == null) yield break;
        var offer = JsonUtility.FromJson<Offer>(reply);
        var signature = client.SignRedemption(Guid.Parse(offer.ticket), Convert.FromBase64String(offer.challenge));
        yield return Post("start", "{\"ticket\":\"" + offer.ticket + "\",\"signature\":\"" +
            Convert.ToBase64String(signature) + "\"}");
        if (reply == null) yield break;
        var start = JsonUtility.FromJson<Binding>(reply);
        client.ActivateSession(new CertaelSessionBinding {
            SessionId = start.session, GameId = "arena", EnvironmentId = "dev", MatchId = "round",
            BuildId = "demo", ExpiresAtUnix = start.expires, InitialSequence = 1,
            BindingDigest = Convert.FromBase64String(start.digest)
        });
        token = start.token;
        message = "Collect crystals or strike an adjacent rival. First to five wins.";
        yield return Move(0);
    }

    private IEnumerator Move(byte command)
    {
        busy = true;
        string body = "{\"token\":\"" + token + "\"";
        if (command != 0)
        {
            byte[] data = client.AuthorizeAction("arena.turn", "arena.Move.v1", 1, new[] { command });
            body += ",\"envelope\":\"" + Convert.ToBase64String(data) + "\"";
        }
        yield return Post("play", body + "}");
        if (reply == null) yield break;
        view = JsonUtility.FromJson<State>(reply);
        if (command != 0) message = view.reason;
        if (view.result != "") { message = view.result; yield break; }
        refresh = Time.unscaledTime + 0.35f;
        busy = false;
    }

    private void Update()
    {
        if (!busy && Time.unscaledTime >= refresh) StartCoroutine(Move(0));
    }

    private void OnGUI()
    {
        GUILayout.BeginArea(new Rect((Screen.width - 480) / 2, 60, 480, 260), GUI.skin.box);
        GUILayout.Label("Relay     /     You [A]     Rival [B]     Crystal [*]");
        if (view != null)
        {
            GUILayout.BeginHorizontal();
            for (int i = 0; i < 9; i++)
                GUILayout.Box(i == view.cell ? "A" : i == view.other ? "B" : i == view.gem ? "*" : " ", GUILayout.Height(44));
            GUILayout.EndHorizontal();
            GUILayout.Label($"Score {view.score} / 5     Coins {view.coins}     Shield {view.shields}");
            GUILayout.BeginHorizontal();
            GUI.enabled = !busy && view.joined == 2;
            byte n = 1;
            foreach (string label in new[] { "Left", "Right", "Strike", "Shield (1 coin)" })
            {
                if (GUILayout.Button(label, GUILayout.Height(44))) StartCoroutine(Move(n));
                n++;
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }
        GUILayout.Label(view != null && view.joined < 2 ? "Waiting for another player" : message);
        GUILayout.EndArea();
    }

    private void OnDestroy() => client?.Dispose();
}
