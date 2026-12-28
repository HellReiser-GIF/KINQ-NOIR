# Windows 1.3.6 — local candidate changelog

**Status:** source candidate only. No public release, no stable catalogue or public
download URL changes. Production Windows/Android/TV release remains 1.3.5.

## Changes under test

- Local aggregate history (up to 8 manual full checks per service/slot), a
  response/no-response/not-tested breakdown and accessible visual observation bars.
- Median measured response time when the sample contains timed responses;
  missing timing is never replaced with zero. This is not a streaming or game benchmark.
- Explicit update UI states: not checked, verified catalogue response, downloaded verified
  archive, removed download; time, size and already verified SHA-256 metadata where present.
- Existing incompatible signed catalogue fallback handles InvalidDataException without
  accepting incompatible signatures, changing the trust key or deleting existing state.

## Release gate

The current separately signed catalogue sequence 3 authorizes clients 1.3.3–1.3.5 only.
1.3.6 must reject it as incompatible. No signing material, trust bounds, catalogue
content or verification rules have been changed. A compatible new catalogue signed
with the existing trusted key, and Windows CI/physical Windows checks, are required
before any eventual full release. Do not mark the candidate stable or publish it
before those gates pass. Existing bundled fallback remains available; this candidate
does not expand its strategy engine, traffic routing, probe targets or methods.

See [diagnostic observation details](DIAGNOSTIC-OBSERVATIONS-1.3.6.md).
