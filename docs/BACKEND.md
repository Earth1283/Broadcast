# Backend and client requests

Campus Relay and the teacher web app share one Supabase project. Classroom traffic uses a bound device identity. The teacher app uses Supabase accounts whose Auth metadata has `role: admin`. Claimed homeroom and director accounts get extra permissions through their server-side assignments. The maintainer additionally has `maintainer: true`. The database derives identity and classroom binding from the JWT. A teacher's display signature is just message content.

## Send from Campus Relay

Open **Send** from the Windows tray menu. Choose **Classroom device** to use this PC's binding, or **Teacher account** and sign in with an existing teacher email and password. Choose an operation, fill in the generated fields or edit the synchronized JSON, then click **Send request**. The **JSON schema** tab lists the parameters, required fields, types, and variants. The **Server response** tab shows the HTTP status and body. The window keeps drafts in memory and preserves the request ID on retry. **Load example** starts a fresh payload and generates a new ID for operations that use client-generated IDs.

The window sends JSON RPCs to the configured school project. It keeps teacher credentials out of settings and uses a separate in-memory teacher session. The [request catalog](../apps/classroom/Broadcast.Core/RpcRequests.cs) defines the examples and structural validation. SQL checks current permissions and business rules such as classroom assignments, time limits, and valid delivery IDs. Use the teacher web app for file bytes, preview viewing, and teacher account claims. Use Relay's setup for registering a PC and its preview controls for sharing preview frames.

For example, the `create_broadcast · banner` schema accepts this request. Supply a fresh UUID on a new send and keep it for retries. The example targets the maintainer's Test room.

```json
{
  "p_id": "d23b7812-d021-47c6-924c-6459da91462f",
  "p_body": "Example banner",
  "p_classrooms": ["Test"],
  "p_source": null,
  "p_teacher_name": "Test operator",
  "p_repeat_count": 0,
  "p_auto_close": true,
  "p_emotion": "normal",
  "p_voice_type": 101001,
  "p_style": "banner",
  "p_banner_position": "top"
}
```

Open **Traffic (流量)** and enable **Capture traffic (捕获流量)** to see the most recent 200 backend HTTP exchanges from the device and teacher clients in Send, including background requests from the same device client. Each entry shows local time, method, route category, status and elapsed time. File downloads measure time to response headers. The log excludes headers, query strings, file paths, bodies, WebSocket messages and other applications. Stop capture to freeze the log. Clear it or close Send to discard it.

Open **Network topology (网络拓扑)** for the configured Relay connection. Sign in as a teacher first to include classroom devices. **Refresh** requests a new `classroom_status` snapshot. Online reflects the backend's connection flag and heartbeat within 270 seconds. The view shows logical service connections and classroom bindings. It does not scan the LAN.

## Routes and data flow

| Surface | Client sends | Server role |
| --- | --- | --- |
| Auth `POST /auth/v1/token?grant_type=password` | Email and password | Issues a session. Teacher accounts use their password. A registered classroom uses its fixed device credential. |
| Auth `POST /auth/v1/token?grant_type=refresh_token` | Refresh token | Rotates the session. Relay keeps the session in memory and can sign the device back in with its fixed credential. |
| PostgREST `POST /rest/v1/rpc/<name>` | JSON object whose keys match the RPC arguments | Postgres validates the request and runs the transaction. The client sends the project `apikey` and its own bearer JWT. |
| PostgREST `GET /rest/v1/<table>` | Table name, columns, filters, sorting | Row-level security (RLS) controls visibility. Application clients write public data through RPCs. |
| Edge `POST /functions/v1/broadcast-api` | JSON action or server cleanup request | Handles Auth account provisioning and Storage cleanup. |
| Storage `/storage/v1/object/…` | File bytes, preview JPEGs, or object reads | Private buckets use Storage RLS and the caller's JWT. |
| Realtime `/realtime/v1/websocket` | Phoenix join, token updates, and keepalive frames | Postgres Changes signal the app to fetch current state. Relay only uses database change subscriptions. |
| Tencent Cloud TTS | Text and voice settings from Relay | Separate service. Supplies speech audio directly to the PC for local playback. |

### Device RPCs

| Request | Arguments | Result or effect |
| --- | --- | --- |
| `display_state` | `{}` | Current classroom's desktop items, timetable, subject and bell catalog, birthdays, and preview plan. |
| `device_heartbeat` | Optional `p_connected`, default true | Updates presence and returns `active`, `classroom_id`, `server_now`, and current desktop and preview state. |
| `pending_deliveries` | `{}` | Combined `broadcasts` and `files` batches for recovery. |
| `pending_broadcasts`, `pending_file_transfers` | `{}` | Individual batches with `server_now` and `items`. |
| `start_delivery` | `p_delivery` UUID | Boolean claim for a live broadcast. A successful manual claim consumes the receiver's ability to start that delivery. |
| `ack_delivery` | `p_delivery`, `p_event`, `p_at`, optional `p_error` | Records an actual event on the bound device. Events are `received`, `displayed`, `playing`, `played`, `audio_failed`, `finished`, and `failed`. |
| `ack_file_delivery` | `p_delivery`, `p_event`, `p_at`, optional `p_error`, `p_saved_name` | Records `received`, `downloaded`, or `failed`. A downloaded receipt requires the saved filename. |

The device subscribes to `deliveries` and `file_deliveries` inserts filtered to its device ID. It also listens for changes to `display_items`, `schedules`, `subjects`, `lesson_bells`, and `birthdays`, and updates to its `classrooms` row. At startup and on reconnect it recovers pending work. The live connection sends a socket heartbeat every 20 seconds, checks recovery every 40 seconds, and sends a device heartbeat every 120 seconds. Classroom status treats a device as offline after 270 seconds without a valid heartbeat.

The teacher app uses Postgres Changes on `devices`, `classrooms`, `deliveries`, `file_transfers`, `file_deliveries`, `display_items`, `board_drafts`, `schedules`, `subjects`, `lesson_bells`, `birthdays`, and `feedback` to refresh the relevant views. Feedback comments update the parent feedback timestamp to trigger that refresh.

### Teacher RPCs

| Area | RPCs | Access and effects |
| --- | --- | --- |
| Startup and rooms | `teacher_startup`, `classroom_status` | Teacher. Returns status and per-room permissions. Startup also includes schedules and bells. |
| Broadcasts | `create_broadcast`, `broadcast_history` | Teacher. Creates a fullscreen alert or banner and delivery rows in one transaction. Starts expire after 30 seconds. The current limits are 200 fullscreen or 80 banner code points. Grade and homeroom pause windows affect delivery. |
| Desktop items | `create_display_item`, `update_display_items`, `remove_display_items`, `copy_display_items`, `display_overview` | Teacher. Boards, notes, timed countdowns, and day counts. Start and end times control on-screen visibility. |
| Board drafts | `save_board_draft`, `delete_board_draft` | Teacher. Saves drafts or schedules future boards. |
| Timetable and birthdays | `set_schedule`, `set_birthdays` | Teacher while a class is unclaimed. Once claimed, assigned homeroom, grade director, or maintainer. |
| Subjects and bells | `add_subject`, `delete_subject`, `set_lesson_bells` | Teacher. Subject deletion checks timetable usage. |
| Makeup days | `set_makeup_day`, `set_makeup_scope` | Maintainer. Maps a weekend date to a weekday for a class or scope. A null weekday cancels it. |
| Binding | `bind_device`, `unbind_device` | A teacher or server can bind a registered device to an available room. Moving between rooms requires unbind permissions for both. Unbinding requires the assigned homeroom, director, or maintainer. |
| Classroom controls | `set_screen_hidden`, `set_schedule_hidden`, `set_screen_preview`, `set_roster_enabled`, `set_broadcast_mute` | Assigned homeroom, director, or maintainer. Weekly roster cards are available for supported grade 8 rooms. |
| Grade broadcast pause | `set_grade_mute` | Director of the grade or maintainer. |
| Preview metadata | `screen_previews` | Teacher. Returns enabled classrooms and their latest eligible image timestamps. |
| Login lookups | `homeroom_for_name`, `director_for_name`, `director_claim_for_name` | The first two also support pre-login lookup. Director claim status requires an authenticated session. |
| File delivery | `prepare_file_transfer`, `send_file_transfer`, `file_transfer_history` | Teacher. Reserve the path with ID, filename, size, destinations, and signature, upload the file, then send by ID. The size limit is 10 MiB and downloads expire after 24 hours. |
| Feedback | `submit_feedback`, `comment_feedback`, `set_feedback_status` | Any teacher can submit and comment. The maintainer sets status. |

See [API contract](CONTRACT.md) for exact argument semantics. Authenticated callers can also invoke small SQL helpers used by policies and RPCs, such as `device_classroom`, `owns_device`, `is_admin`, `is_maintainer`, `is_homeroom`, `can_manage`, `can_unbind`, `manages_grade`, `preview_reader`, `preview_writer`, and `can_download_classroom_file`. The public `name_key` helper normalizes lookup names. Desktop-state builders, preview scheduling internals, and `*_unchecked` implementations are called within the database.

### Public tables, Storage, and jobs

| Data | Direct client reads |
| --- | --- |
| `classrooms`, `devices` | Teacher sees room and device status. A device sees its own identity and bound room. |
| `broadcasts`, `deliveries` | Teacher reads history. A device can read only its own current-room delivery rows, with playable bodies obtained through the pending RPC. |
| `display_items`, `schedules`, `birthdays` | Teacher reads all rows. A device can read its own current room's rows. |
| `subjects`, `lesson_bells` | Signed-in callers read the shared subject catalog and bell times. |
| `board_drafts`, `file_transfers`, `feedback`, `feedback_comments` | Teacher reads rows directly or through the associated history API. |
| `file_deliveries` | Teacher or the device currently assigned to the delivery. |
| `homerooms`, `grade_directors`, `roster.cards`, `roster.pending` | Server-managed. Clients get the allowed information via lookups, status, or desktop state. |

- **Edge actions.** `register-device` takes `classroom_id` and `name`, creates a device account, binds it, and returns its device session and fixed credential. `claim-homeroom` takes `classroom_id` and `password`. `claim-director` takes `grade` and `password`. Both claim operations authenticate the caller as a teacher and return the claimed account's session.
- **Classroom files.** Teachers upload bytes to their own reserved `classroom-files/<request UUID>/file` object. Storage lets the assigned device download an unfinished, unexpired transfer. Relay checks the declared byte length, saves without overwriting an existing desktop file, and queues a receipt.
- **Screen preview.** Relay uploads a JPEG to `screen-previews/<classroom>.jpg` only for an enabled, bound classroom within its preview window and with a locally chosen source. Teachers use `screen_previews` to find eligible image versions and download them from the private bucket. Relay samples about every 30 seconds and skips identical frames. Local media frames carry a `MEDIA PREVIEW` label. The Status window shows the source, activity, and most recent successful upload for the current choice.
- **Cleanup.** The server's file cleanup job uses a Vault token with the Edge Function. The service-only `file_cleanup_candidates` RPC identifies objects that the function removes through Storage.
- **Weekly roster.** An internal scheduled job pulls the grade 8 roster feed using a Vault URL and renders the current week's cards into device desktop state. Client requests can toggle eligible cards. Feed polling and stored roster data use the private `roster` schema.
