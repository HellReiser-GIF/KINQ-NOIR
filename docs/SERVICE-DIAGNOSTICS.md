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

### Последовательные замеры A/B и локальный отчёт

- Выберите слот A или B, затем выполните полную проверку нужного сервиса. Слоты не меняют сетевые параметры и не запускают другой профиль. Для сравнения пользователь сам выбирает другой профиль в обычном интерфейсе; диагностика распознаёт активный профиль менеджера до и после замера, но не подтверждает путь пакетов. Сравнение разницы разрешено только для двух полных замеров одного сервиса, разных подтверждённых профилей одной установки и режима. Состояние внешней сети может измениться между замерами.
- «Повторить без ответа» выполняет только фиксированные цели без HTTP-кода (тайм-аут, DNS, TLS или сетевое соединение), исключает ответы 4xx/5xx, отклонённый WebSocket и цели, ограниченные по безопасности. Требуется тот же подтверждённый профиль; повтор — отдельный неполный замер, предыдущая полная проверка не смешивается с ним.
- Для каждого сервиса и слота сохраняется последний замер, последний полный замер и отдельно последний полный успешный транспортный замер (все HTTPS-цели дали ответ, а WSS upgrade, если предусмотрен, подтверждён). Результат локальный, отмена не сохраняет неполные данные. Это не гарантия работы сервиса.
- «Сохранить обезличенный отчёт» открывает стандартный диалог сохранения TXT. В отчёте только фиксированные идентификаторы целей, коды и время ответа, краткие стандартизированные пояснения; не включаются сетевые идентификаторы, IP, пути, URL, токены, названия/хеши профилей, свободный текст исключений или время замера. Никаких отправок данных.
