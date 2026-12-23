# Campus Relay for Windows

1. If the original client is running, right-click its icon beside the Windows clock and select 退出广播. Ask the school administrator to enter the Broadcast password.
2. Extract the ZIP into a new folder, then double-click CampusRelay.exe. Stay on the same PC and Windows account.
3. If Relay cannot find the original startup installation during import, it checks `D:\appsettings.local.json` and then `D:\appsettings.json`. Check your school’s server address and select 连接校园广播 (Connect). If you see 选择原广播程序 instead, choose Broadcast.Classroom.exe from the original installation. Right-click its desktop shortcut and select Open file location to find it. Relay reads the settings beside it without launching the selected program.
4. Wait for your class and 在线 (Online). Close the window. Relay keeps running behind the blue waveform icon near the clock.

If Relay asks for a password during setup, the current account needs a classroom binding. Ask the school administrator to enter the Broadcast password. Importing settings with a valid binding requires no password.

The fork remembers the absolute path and server address in %LOCALAPPDATA%\BroadcastClassroom\schedule-client-config.json. It reads the selected file in place on each launch. Keep that file accessible to your normal Windows account. If the file is moved or unavailable, select a readable file for the same service. A changed server address blocks reuse. The client does not elevate or alter file permissions.

For a new installation, rename appsettings.example.json to appsettings.json and configure it according to Windows.md. That guide describes the original receiver. In this package the executable is CampusRelay.exe. Never share configured files.

Launch CampusRelay.exe under the same Windows profile on the same PC and backend. Windows protects the existing device credential for this user. The two builds share the binding, receipt queue and login startup entry. Starting a configured build with the existing binding updates startup to that executable. To switch back, exit this build and launch the original client. Unbinding the device affects both builds.

Open 本周课表与小组件 from the tray. Relay starts the timetable companion when an enabled widget has a timetable to display or when you open the timetable or settings. Switch between week and day, show or hide the widget, change theme, scale from 80% to 150%, or reset its position. Drag the widget or right-click for corner placement, locking and compact mode. Hide or quit from the widget menu hides the widget only. The receiver continues running. Timetable edits and server visibility remain controlled by the teacher app. Lessons without times appear below the grid. If all times are missing, Relay lists the courses by date.

### When the timetable looks empty

Open 本周课表与小组件 from the tray to check the status. Relay waits for the first sync and retries automatically after a dropped connection. While reconnecting, it labels the last synchronized timetable. If the school has hidden the timetable or has yet to publish it, the desktop widget stays hidden. Both cases produce the same server response.

If today is empty, choose 查看本周课表 to see other days. Choose 预览课表示例 to try a sample in settings. Sample classes stay in the preview.

The optional WPF companion uses the Class Schedule grid and themes and adapts its widget from Earth1283/class-sched at 8e1b1a559197f2e07559c3f11c7a4b95e1e0705b. Its source and license are included in Source.zip. To build, keep sched and broadcast as sibling directories and run bash scripts/publish-schedule.sh from broadcast with .NET 10 and Python 3. Serve only artifacts/download with python3 -m http.server 9003 --bind 0.0.0.0 --directory artifacts/download.

## Personalize your desktop

Open **Status (状态)** from the tray or the setup window to check the classroom connection, last successful connection during this session, pending receipts, preview requests, speech settings, schedule, and client version. The window refreshes every three seconds using local information. Opening it sends no test broadcasts or screen captures.

Open **Send (发送)** from the tray to send a JSON request to your configured school server. Choose an operation, fill in the request fields or edit the synchronized JSON, and select **Send request**. Teacher operations require a teacher sign-in.

Open **Traffic (流量)** and enable **Capture traffic (捕获流量)** to see the most recent 200 backend HTTP exchanges from the device and teacher clients in Send, including background requests from the same device client. Each entry shows local time, method, route category, status and elapsed time. File downloads measure time to response headers. The log excludes headers, query strings, file paths, bodies, WebSocket messages and other applications. Stop capture to freeze the log. Clear it or close Send to discard it.

Open **Network topology (网络拓扑)** for the configured Relay connection. Sign in as a teacher first to include classroom devices. **Refresh** requests a new `classroom_status` snapshot. Online reflects the backend's connection flag and heartbeat within 270 seconds. The view shows logical service connections and classroom bindings. It does not scan the LAN.

Under **Fullscreen and banners (全屏与横幅)** you can center the banner message, adjust its height from 100 to 180 px, and set opacity from 70% to 100%. Lower opacity reveals more of the desktop behind the banner.

Right-click the blue waveform near the Windows clock. Select **个性化设置与预览**. You can also select **先预览桌面布局** on the setup screen before binding. The previews use sample content and do not post messages or send delivery receipts.

- **桌面布局** — Drag the timetable to a free position in the sample desktop. Choose the default corners for notes, countdowns, and timers, and set margins, gaps, opacity, and stacking. You can drag the actual widgets directly on the desktop.
- **便签与计时** — Choose visible categories, note size and order, board size and whether timers stay in the corner.
- **课表小组件** — Choose card, glass or text, adjust size and appearance, and decide how much schedule detail to show. Drag the actual widget to set a custom position.
- **每周课表** — Choose day or week, theme, course colors, row spacing, time format, weekend visibility and indicators. Scheduled weekend classes remain visible.
- **全屏与横幅** — Set the contrast, text size, bold weight, emotion colors, icons and banner position.
- **语音与启动** — Limit speech volume and repeats, temporarily mute speech or change the switch prompt. Muting preserves the text and reports skipped speech through the existing audio failure event.
- **隐私** — Open **管理屏幕预览** to set a default for future preview requests or manage a current request. Under **广播预告**, set separate delays for fullscreen broadcasts and banners. **允许取消显示** makes cancellation available during the delay. Turn off **启用广播预告** to show waiting and incoming broadcasts directly. A delay of zero bypasses review for that type of broadcast.

Choose **应用设置 (Apply settings)** to save and keep editing, **保存并关闭 (Save and close)** to save and exit the editor, or **取消** to discard unapplied changes. **恢复默认** previews the defaults before saving. Layout changes apply to open desktop items. Appearance and speech changes apply to new deliveries. During broadcast review, 修改 opens a local draft, 确认修改 applies it, and 立即显示 shows the original. The original appears automatically after the delay unless it expires first. Canceling stops display locally and sends no outcome receipt. The teacher site can still see the earlier received and started status. Originals edited, replaced or expired during review report a delivery failure. Muted speech reports an audio failure. These receipts omit the local choice and edited text. Teachers can still see outcomes and timing. Live screen previews can show any visible settings or drafts. Modified text is labeled 本地修改. Preferences are saved under %LOCALAPPDATA%\BroadcastClassroom\relay-profile.json.

## Move desktop widgets

Drag the timetable, notes group, day counter, or corner timer on the desktop. Relay remembers each position for the current Windows account, including when a widget disappears and returns. Right-click notes, the day counter, or the corner timer and choose **恢复角落位置** to return to its default corner. The timetable’s right-click menu also offers corner placement and a position lock. Use **缩小** before moving a fullscreen timer.

## Manage individual items

Select **管理桌面内容** from the tray. Uncheck an item to hide it or select **排在最前** to move a note to the front. **恢复所有单项** clears these local choices. Item choices last for the session and never delete school content. An entire category hidden in settings stays hidden until you enable it there.

## Screen preview and privacy

After binding, open **屏幕预览与隐私** from the tray, or choose **管理屏幕预览** under **个性化设置与预览 → 隐私**. Open **默认屏幕预览选项** at any time and choose **保存默认选项**. Relay can ask each time, share the live screen, use a chosen image, video, or folder, decline, or ignore. Relay uses the saved choice for future school-enabled requests. If the saved media is missing, Relay asks before sharing. These settings apply to this device binding and Windows account.

- **允许实时屏幕** shares the primary display, including other apps, for the current break.
- **选择图片或视频** shares the selected image or samples frames from the selected video. **选择文件夹** cycles through supported images and videos directly inside the selected folder. Relay sends a JPEG about every 30 seconds when the frame changes, with a **MEDIA PREVIEW** label on media. It sends no video audio. Video support depends on the codecs installed in Windows.
- **拒绝** displays a local declined status. **忽略** or closing an unanswered prompt dismisses the request. Both stop capture and upload for that request. Reopen the tray controls to change the choice during the same break.
- **停止共享** ends the current share. Changing an automatic sharing default also stops a share using that source.

These choices use the existing server. The teacher site can continue showing the most recently uploaded image after Relay stops sharing. The school can revoke access to that image by turning off preview in Device Management.

## App language

Choose **应用语言 / App language** from the tray or in **个性化设置与预览**. The four choices are **简体中文**, **English**, **搞笑简体中文** and **Unhinged English**. The playful modes add jokes to selected interface labels and sample messages. Teachers’ announcements, names, and schedule entries stay in their original language. Reopen existing dialogs to refresh their text.

## Chinese fonts

Relay and the timetable companion bundle [Noto Sans SC 2.004](https://github.com/notofonts/noto-cjk/releases/tag/Sans2.004) in regular and bold. The apps use the font directly for Simplified Chinese text. You can use the ZIP with your normal Windows account without installing fonts. The package includes the font's SIL Open Font License.
