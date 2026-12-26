# Expanded service diagnostics — candidate 1.3.4

Previous version 1.3.3 checked four endpoints / three unique domains per service.
1.3.4 candidate checks 15 YouTube endpoints / 14 distinct domains and 13 Discord endpoints / 12 distinct domains. These are bounded public targets chosen for different service functions, not a claim that every target is an independent physical server.

## Fixed targets
| Service | Host | Path | Purpose |
|---|---|---|---|
| YouTube | `www.youtube.com` | `/` | Сайт YouTube |
| YouTube | `www.youtube.com` | `/generate_204` | HTTP-запрос YouTube |
| YouTube | `youtube.com` | `/` | Основной домен |
| YouTube | `m.youtube.com` | `/` | Мобильная версия |
| YouTube | `youtu.be` | `/` | Короткие ссылки |
| YouTube | `www.youtube-nocookie.com` | `/` | Встроенный плеер (TLS/HTTP) |
| YouTube | `youtube.googleapis.com` | `/youtube/v3/videos?part=id` | YouTube Data API (без ключа) |
| YouTube | `youtubei.googleapis.com` | `/` | API клиента (TLS/HTTP) |
| YouTube | `i.ytimg.com` | `/` | CDN изображений |
| YouTube | `i9.ytimg.com` | `/` | Альтернативный CDN изображений |
| YouTube | `s.ytimg.com` | `/` | Статические ресурсы |
| YouTube | `yt3.ggpht.com` | `/` | Аватары каналов |
| YouTube | `yt3.googleusercontent.com` | `/` | Аватары каналов (другой CDN) |
| YouTube | `redirector.googlevideo.com` | `/` | Видеоредиректор (TLS/HTTP) |
| YouTube | `manifest.googlevideo.com` | `/` | Сервер манифестов (TLS/HTTP) |
| Discord | `discord.com` | `/` | Сайт Discord |
| Discord | `discord.com` | `/api/v10/gateway` | Публичный Gateway API |
| Discord | `gateway.discord.gg` | `/?v=10&encoding=json` (WSS) | Gateway WebSocket |
| Discord | `cdn.discordapp.com` | `/embed/avatars/0.png` | CDN медиа (TLS/HTTP) |
| Discord | `media.discordapp.net` | `/` | Медиапрокси |
| Discord | `images-ext-1.discordapp.net` | `/` | Прокси изображений 1 |
| Discord | `images-ext-2.discordapp.net` | `/` | Прокси изображений 2 |
| Discord | `updates.discord.com` | `/` | Обновления клиента |
| Discord | `discord.gg` | `/` | Приглашения |
| Discord | `discordapp.com` | `/` | Домен клиента (редирект) |
| Discord | `stable.dl2.discordapp.net` | `/` | Загрузки клиента (TLS/HTTP) |
| Discord | `discord-attachments-uploads-prd.storage.googleapis.com` | `/` | Хранилище вложений (TLS/HTTP; без загрузки) |
| Discord | `discordstatus.com` | `/` | Страница состояния (вспомогательная) |

There is no login, account data, forwarding, video or file download. HEAD responses, including 4xx/5xx, are transport evidence only. A 404 or 401 does not prove service failure; it is deliberately not rendered as functional success. Separate WSS handshake verification remains. Discord status is auxiliary and can respond when Discord itself is inaccessible. Actual video playback, voice (UDP), login and streams are separately checked manually. Windows/Android use the same fixed list, inspect current route explicitly, at most 2 concurrent probes, 7 seconds per probe, cancellable (worst-case approximately one minute per service). No persistent telemetry, no network/settings changes; unknown Android route is refused unless user explicitly selects direct baseline.

Public reference docs:
- https://developers.google.com/youtube/data/reference/rest
- https://support.google.com/youtube/answer/171780
- https://docs.discord.com/developers/events/gateway
- https://docs.discord.com/developers/topics/voice-connections
- https://support.discord.com/hc/en-us/articles/216740328--Windows-How-can-I-run-a-Traceroute-for-Discord

On the maintainer's PC on Dec 27 all 26 listed domains resolved and returned an HTTPS HEAD response, including expected 301, 302, 400, 401, 403, 404, 405 responses. This confirms reachability of those domains in that network only, not a universal connection or playback result.

The previously verified 32 strategy recipes are unchanged. Catalog sequence 2 is signed by the same pinned key and covers clients 1.3.3–1.3.4, not older/future incompatible versions. Apply the new signed catalog from the catalog page after updating if required; bundled fallback remains available.
