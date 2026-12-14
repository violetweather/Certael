// Unity WebGL bridge to the Certael web runtime (certael-web.jspre defines globalThis.CertaelWeb).
// Results return to C# through SendMessage on the CertaelWebClient GameObject.
mergeInto(LibraryManager.library, {
  CertaelWeb_Create: function (objectName, requestId) {
    var target = UTF8ToString(objectName);
    var reply = function (ok, value) {
      SendMessage(target, 'OnCertaelWebResult', JSON.stringify(ok ? { id: requestId, ok: true, value: value }
        : { id: requestId, ok: false, error: value }));
    };
    CertaelWeb.createClient().then(function (client) {
      Module.certaelClient = client;
      reply(true, CertaelWeb.base64(client.publicKey));
    }, function (e) { reply(false, String((e && e.message) || e)); });
  },

  CertaelWeb_SignRedemption: function (objectName, requestId, ticketIdBase64, challengeBase64) {
    var target = UTF8ToString(objectName);
    var reply = function (ok, value) {
      SendMessage(target, 'OnCertaelWebResult', JSON.stringify(ok ? { id: requestId, ok: true, value: value }
        : { id: requestId, ok: false, error: value }));
    };
    var client = Module.certaelClient;
    if (!client) { reply(false, 'CERTAEL_NOT_INITIALIZED'); return; }
    client.signRedemption(CertaelWeb.fromBase64(UTF8ToString(ticketIdBase64)),
      CertaelWeb.fromBase64(UTF8ToString(challengeBase64)))
      .then(function (signature) { reply(true, CertaelWeb.base64(signature)); },
        function (e) { reply(false, String((e && e.message) || e)); });
  },

  CertaelWeb_ActivateSession: function (bindingJson) {
    var client = Module.certaelClient;
    if (!client) return 0;
    try {
      var binding = JSON.parse(UTF8ToString(bindingJson));
      binding.bindingDigest = CertaelWeb.fromBase64(binding.bindingDigest);
      return client.activateSession(binding) ? 1 : 0;
    } catch (e) {
      console.error('Certael: ' + ((e && e.message) || e));
      return 0;
    }
  },

  CertaelWeb_AuthorizeAction: function (objectName, requestId, actionType, requestSchema, schemaVersion, payloadBase64) {
    var target = UTF8ToString(objectName);
    var reply = function (ok, value) {
      SendMessage(target, 'OnCertaelWebResult', JSON.stringify(ok ? { id: requestId, ok: true, value: value }
        : { id: requestId, ok: false, error: value }));
    };
    var client = Module.certaelClient;
    if (!client) { reply(false, 'CERTAEL_NOT_INITIALIZED'); return; }
    client.authorizeAction(UTF8ToString(actionType), UTF8ToString(requestSchema), schemaVersion,
      CertaelWeb.fromBase64(UTF8ToString(payloadBase64)))
      .then(function (envelope) { reply(true, CertaelWeb.base64(envelope)); },
        function (e) { reply(false, String((e && e.message) || e)); });
  }
});
