# Local diagnostic observations

The diagnostic page now retains a chronological list of completed full manual observations:
up to 8 per service and slot A/B, up to 32 total. This is separate from the existing latest,
last full and last successful diagnostic snapshots in 1.3.5. No previously completed
diagnostics are overwritten by the change; the new history starts empty.

- A received HTTP response (including 4xx/5xx) is transport evidence, not proof of service
  functionality.
- A rejected WebSocket Upgrade is identified separately from an absent network response.
- A restricted/nonpublic result is "not tested" and excluded from the attempted-response
  denominator; it is not counted as either success or failure.
- Observed response percentage uses responses divided by attempts (responses + no responses).
  Zero attempts indicate insufficient observations, not 0% success.
- The per-observation median is measured only over responding targets whose response elapsed
  time is known, including real zero-ms measurements. It is not a bandwidth, streaming,
  latency-to-game-server or real-time stability measurement.
- Individual retry results do not affect the history of full observations. No additional
  probes are scheduled or executed. The UI does not rate or select a profile.
- History is local in `kinq-service-diagnostic-trend-v1.json` in the existing settings directory.
  The atomic JSON file is limited to 32 KiB and contains only service/slot/time and aggregate
  counts/timings, not URLs, IPs, account data, profile keys, identifiers or raw error strings.
  A read/write failure does not invalidate the already saved existing diagnostics report.

Update status distinguishes "not checked", verified completed catalog checks, verified downloads
and a removed download. It shows the time of the successful check in the open window, size and
existing SHA-256 verification result, without inventing release notes from unverified text.
Update source, archive validation, confirmation and installation are unchanged.

## Tests

- `npm run check`, `npm test`, `npm run build` inside `Preview/web`.
- Portable local fixture (no live network probes): `dotnet test qa/diagnostics-history-fixture/DiagnosticsHistoryFixture.csproj`
- Actual WPF/WebView2 UI, installer, auto-update and Windows integration remain Windows-only
  validation tasks. This change does not perform those actions.
