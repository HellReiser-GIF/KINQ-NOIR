# Service diagnostics (next release; not a strategy sweep)

From **Доступность и откат**, explicitly press **Проверить YouTube** or
**Проверить Discord**. No automatic probes, profile switches, DNS changes,
or list edits occur. Isolated previews have live probes disabled and game
protection applies. Each service runs four fixed public TLS requests, at
most two in parallel, up to 7 seconds each. Cancel discards an incomplete
report. Requests bypass the system HTTP proxy and use normal Windows
routing/filters, validate public DNS addresses and server certificates,
and do not follow redirects or download bodies.

| Service | Independent evidence |
| --- | --- |
| YouTube | Site, generate_204, image CDN, video redirector TLS/HTTP |
| Discord | Site, public Gateway discovery HTTP endpoint, Gateway WebSocket upgrade, media CDN TLS/HTTP |

A 4xx/5xx or redirect is only an HTTP response. Timing measures the first
headers rather than throughput. The unauthenticated WebSocket check
validates HTTP 101, Upgrade/Connection headers and the RFC6455 challenge;
it sends no Discord IDENTIFY, credentials, heartbeat or content. The
connection is disposed immediately. No chat messages, media, or voice
packets are sent/captured by this feature.

Actual Discord voice uses a separate session-specific endpoint and UDP,
as documented by [Discord Voice](https://docs.discord.com/developers/topics/voice-connections).
The [Gateway documentation](https://docs.discord.com/developers/events/gateway)
identifies the public unauthenticated discovery endpoint and WSS URL.
Neither HTTPS nor Gateway upgrade proves authenticated chat, voice,
streaming, playback, or buffering. Follow the manual instructions on the
page only in your own authorized client. A 60-second manual playback is
not an automated benchmark and no observation is stored.

## QA before release

- Compile native app and run KinqServiceDiagnosticsTests and existing
  health tests; verify bad challenge, HTTP error and cancellation fixtures.
- Run TypeScript checks and web tests, render the actual WebView page;
  verify both buttons, result rows, cancellation, game guard, isolated
  runtime rejection, and persistent profiles/settings unchanged.
- Verify on Windows against user-authorized real network. No media or
  account is accessed by automated probes.
