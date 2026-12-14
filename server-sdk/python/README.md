# Certael server SDK for Python

Core 0.5.0-alpha.1 uses Python version `0.5.0a1`. Use a fresh virtual environment and keep the previous one for rollback. Run these commands from `server-sdk/python` in the extracted SDK archive.

```bash
python -m pip install ./certael_server-0.5.0a1-py3-none-any.whl
python -m pip show certael-server
```

Requires Python 3.10 or newer and `cryptography`.

- `verify_envelope` strictly decodes and verifies a canonical action envelope.
- `handle_action` (async) verifies, admits once, executes your trusted mutation,
  and commits result and events atomically.
- `CertaelApiClient` calls the Core API over mTLS with the standard library. It
  blocks; use `asyncio.to_thread` inside async servers.

Confirm the reported version is `0.5.0a1`. See [Server SDKs](../../docs/server-sdks.md) in the same bundle.

```bash
pip install -e ".[test]"
pytest
```
