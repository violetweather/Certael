# Certael server SDK for Java

When moving the server to 0.5.0-alpha.1, use the JAR and POM shipped together under `server-sdk/java`. Verify `SOURCE_COMMIT` in the archive root before installing into a staging Maven repository.

```xml
<dependency>
  <groupId>io.github.violetweather</groupId>
  <artifactId>certael-server</artifactId>
  <version>0.5.0-alpha.1</version>
</dependency>
```

Install the JAR and POM from the extracted release bundle in your local Maven repository first.

```bash
mvn install:install-file -Dfile=certael-server-0.5.0-alpha.1.jar -DpomFile=pom.xml
```

Requires Java 21. Ed25519 comes from the JDK; the only runtime dependency is
Jackson for the control-plane client.

- `EnvelopeVerifier.verify` strictly decodes and verifies a canonical action envelope.
- `ActionHandler.handle` verifies, admits once, executes your trusted mutation,
  and commits result and events atomically. It blocks; run it on virtual threads.
- `CertaelApiClient` calls the Core API over mTLS.

See [Server SDKs](../../docs/server-sdks.md).

```bash
mvn -B verify
```
