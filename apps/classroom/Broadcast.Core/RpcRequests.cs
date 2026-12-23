using System.Text.Json.Nodes;

namespace Broadcast.Core;

public static class RpcRequests
{
    private static readonly RequestShape Id = Text(Guid.Empty.ToString(), "uuid");
    private static readonly RequestShape NewId = Formatted("uuid", () => Guid.NewGuid().ToString());
    private static readonly RequestShape Room = Text("Test");
    private static readonly RequestShape Rooms = ArrayOf(Room, 1);
    private static readonly RequestShape ItemIds = ArrayOf(Id, 1);
    private static readonly RequestShape Teacher = Text("");
    private static readonly RequestShape Time = Formatted("date-time", () => DateTimeOffset.UtcNow.ToString("O"));
    private static readonly RequestShape End = Formatted("date-time", () => DateTimeOffset.UtcNow.AddHours(1).ToString("O"));
    private static readonly RequestShape Date = Formatted("date", () =>
    {
        var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        var saturday = today.AddDays((6 - (int)today.DayOfWeek + 7) % 7);
        return saturday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    });
    private static readonly RequestShape DayCountDate = Formatted("date", () =>
        TomorrowInShanghai().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    private static readonly RequestShape DayCountEnd = Formatted("date-time", () =>
        TomorrowInShanghai().Date.AddDays(1).AddSeconds(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'+08:00'"));
    private static readonly RequestShape Board = Object(Field("entries", ArrayOf(Text(), 1, 12)), Optional("title", Text()),
        Optional("theme", Choices("plain", "festive", "joyful", "fresh", "tech", "safety")), Optional("flag", Flag()));
    private static readonly RequestShape Note = Object(Field("text", Text()), Field("color", Choices("yellow", "blue", "green", "pink")),
        Optional("font_size", Integer(20, 18, 28)));
    private static readonly RequestShape Countdown = Object(Optional("label", Text()), Optional("fullscreen", Flag()));
    private static readonly RequestShape DayCount = Object(Field("date", DayCountDate), Optional("label", Text()),
        Optional("fullscreen", Flag(false, exact: true)));

    public static IReadOnlyList<RpcRequest> Device { get; } = System.Array.AsReadOnly<RpcRequest>([
        Rpc("display_state", "读取当前教室的桌面内容和课表。"),
        Rpc("pending_deliveries", "查询等待处理的广播和文件。"),
        Rpc("pending_broadcasts", "查询尚未开始且仍有效的广播。"),
        Rpc("pending_file_transfers", "查询尚未完成且仍有效的文件传输。"),
        Rpc("device_heartbeat", "更新此设备的在线状态，并读取教室状态。", Optional("p_connected", Flag(true))),
        Rpc("start_delivery", "为接收端占用一条广播。成功后，自动接收器将无法再次开始这条广播。", Field("p_delivery", Id)),
        Rpc("ack_delivery", "记录此设备实际发生的广播事件。", Field("p_delivery", Id),
            Field("p_event", Choices("received", "displayed", "playing", "played", "audio_failed", "finished", "failed")),
            Field("p_at", Time), Optional("p_error", Nullable(Text()))),
        Rpc("ack_file_delivery", "记录此设备的文件传输事件。已下载的回执需要保存的文件名。", Field("p_delivery", Id),
            Field("p_event", Choices("received", "downloaded", "failed")), Field("p_at", Time),
            Optional("p_error", Nullable(Text())), Optional("p_saved_name", Nullable(Text()))),
    ]);

    public static IReadOnlyList<RpcRequest> TeacherAccount { get; } = System.Array.AsReadOnly<RpcRequest>([
        Rpc("classroom_status", "读取教室绑定、设备状态和管理权限。"),
        Rpc("teacher_startup", "读取启动数据，包括教室、课表和铃声时间。"),
        Broadcast(false), Broadcast(true),
        History("broadcast_history", "读取广播历史记录及回执。"),
        CreateDisplay("board", Board, "board", Field("p_ends_at", End), Optional("p_starts_at", Nullable(Time))),
        CreateDisplay("note", Note, "note", Field("p_ends_at", End), Optional("p_starts_at", Nullable(Time))),
        CreateDisplay("countdown", Countdown, "countdown", Optional("p_ends_at", Nullable(End)),
            new RequestField("p_duration_seconds", Integer(300, 60, 43200) with { Nullable = true }, Optional: true, IncludeExample: true)),
        CreateDisplay("countdown", DayCount, "day count", Field("p_ends_at", DayCountEnd)),
        Rpc("display_overview", "读取当前或已排期的桌面内容。"),
        Rpc("copy_display_items", "将选定的桌面内容复制到目标教室。", Field("p_request", NewId), Field("p_ids", ItemIds),
            Field("p_classrooms", Rooms), Field("p_teacher_name", Teacher)),
        UpdateDisplay("board", Board), UpdateDisplay("note", Note),
        UpdateDisplay("countdown", Countdown), UpdateDisplay("day count", DayCount, DayCountEnd),
        Rpc("remove_display_items", "移除选定的桌面内容。", Field("p_ids", ItemIds)),
        Rpc("save_board_draft", "保存公告草稿，或设置发布时间来排期。", Field("p_id", NewId), Field("p_content", Board),
            Field("p_classrooms", ArrayOf(Room, 0)), Field("p_teacher_name", Teacher),
            Optional("p_ends_at", Nullable(End)), Optional("p_publish_at", Nullable(Time))),
        Rpc("delete_board_draft", "删除草稿或尚未发布的公告。", Field("p_id", Id)),
        Rpc("set_schedule", "替换课表。班级已认领后需要该班的管理权限。", Field("p_classroom", Room),
            Field("p_days", ArrayOf(ArrayOf(Text("math"), 0, 12), 5, 5)), Field("p_teacher_name", Teacher),
            Optional("p_duties", Nullable(ArrayOf(Object(Field("task", Text()),
                Field("days", ArrayOf(Text(), 5, 5))), 0, 8)))),
        Rpc("set_birthdays", "替换生日名单。班级已认领后需要该班的管理权限。", Field("p_classroom", Room),
            Field("p_students", ArrayOf(Object(Field("name", Text()), Field("date", Text("01-01"))), 0, 80)),
            Field("p_teacher_name", Teacher)),
        Rpc("add_subject", "添加共享科目。", Field("p_label", Text()), Optional("p_rest", Flag())),
        Rpc("delete_subject", "删除未被课表使用的自定义科目。", Field("p_id", Text())),
        Rpc("set_lesson_bells", "替换周一至周五的铃声时间。", Field("p_days", ArrayOf(ArrayOf(Text("08:00-08:40"), 0, 12), 5, 5))),
        Rpc("set_makeup_scope", "设置或取消整个年级的周末补课。需要维护者权限。", Field("p_scope", Choices("Test", "8", "9")),
            Field("p_date", Date), Field("p_weekday", Nullable(Integer(1, 1, 5)))),
        Rpc("set_makeup_day", "设置或取消某个班级的周末补课。需要维护者权限。", Field("p_classroom", Room),
            Field("p_date", Date), Field("p_weekday", Nullable(Integer(1, 1, 5)))),
        Rpc("set_screen_hidden", "切换教室桌面内容。需要设备管理权限。", Field("p_classroom", Room), Field("p_hidden", Flag())),
        Rpc("set_schedule_hidden", "切换教室课表。需要设备管理权限。", Field("p_classroom", Room), Field("p_hidden", Flag())),
        Rpc("set_screen_preview", "切换教室的预览请求。需要设备管理权限。", Field("p_classroom", Room), Field("p_enabled", Flag())),
        Rpc("set_roster_enabled", "切换受支持班级的周名单。需要设备管理权限。", Field("p_classroom", Text("8-1")), Field("p_enabled", Flag())),
        Rpc("screen_previews", "读取已启用预览的版本时间。"),
        Rpc("bind_device", "将现有设备绑定到教室。移动设备时需要两个教室的权限。",
            Field("p_device", Id), Field("p_classroom", Room), Field("p_name", Text())),
        Rpc("unbind_device", "解除设备绑定。需要设备管理权限。", Field("p_classroom", Room)),
        Rpc("set_broadcast_mute", "设置或取消班级的广播暂停。需要设备管理权限。", Field("p_classroom", Room),
            Field("p_from", Nullable(Time)), Field("p_until", Nullable(End))),
        Rpc("set_grade_mute", "设置或取消年级的广播暂停。需要年级主任或维护者权限。", Field("p_grade", Choices("8", "9")),
            Field("p_from", Nullable(Time)), Field("p_until", Nullable(End))),
        Rpc("homeroom_for_name", "查询姓名对应的班级和认领状态。", Field("p_name", Text())),
        Rpc("director_for_name", "查询姓名对应的年级。", Field("p_name", Text())),
        Rpc("director_claim_for_name", "查询姓名对应的年级和认领状态。", Field("p_name", Text())),
        History("file_transfer_history", "读取文件传输历史记录及回执。"),
        Rpc("prepare_file_transfer", "预留文件上传位置。文件字节由教师网页上传。", Field("p_id", NewId),
            Field("p_filename", Text()), Field("p_size", Integer(1, 1, 10 * 1024 * 1024)), Field("p_classrooms", Rooms), Field("p_teacher_name", Teacher)),
        Rpc("send_file_transfer", "向已绑定的目标教室发送已上传的文件。", Field("p_id", Id)),
        Rpc("submit_feedback", "发布教师反馈。", Field("p_id", NewId), Field("p_kind", Choices("feature", "bug", "other")),
            Field("p_body", Text()), Field("p_teacher_name", Teacher)),
        Rpc("comment_feedback", "回复教师反馈。", Field("p_id", NewId), Field("p_feedback", Id),
            Field("p_body", Text()), Field("p_teacher_name", Teacher)),
        Rpc("set_feedback_status", "更新反馈状态。需要维护者权限。", Field("p_feedback", Id),
            Field("p_status", Choices("open", "doing", "install", "done", "declined"))),
    ]);

    private static RpcRequest Broadcast(bool banner)
    {
        var style = banner ? "banner" : "fullscreen";
        return new("create_broadcast", banner ? "向目标教室发送横幅，最多 80 字。" : "向目标教室发送全屏广播，最多 200 字。",
            Object(Field("p_id", NewId), Field("p_body", Text()), Field("p_classrooms", Rooms), Field("p_source", Nullable(Id)),
                Field("p_teacher_name", Teacher), Field("p_repeat_count", Integer(banner ? 0 : 1, 0, banner ? 0 : 4)),
                Field("p_auto_close", Flag(true, exact: banner)), Field("p_emotion", Choices("normal", "happy", "sad", "angry", "warning")),
                Field("p_voice_type", IntChoices(101001, 101004, 101011, 101013, 101016)),
                Field("p_style", Choices(style)), Field("p_banner_position", Choices("top", "bottom"))), style);
    }

    private static RpcRequest CreateDisplay(string kind, RequestShape content, string variant, params RequestField[] timing) =>
        new("create_display_item", "在目标教室创建桌面内容。",
            Object([Field("p_request", NewId), Field("p_kind", Choices(kind)), Field("p_classrooms", Rooms),
                Field("p_content", content), Field("p_teacher_name", Teacher), .. timing]), variant);

    private static RpcRequest UpdateDisplay(string variant, RequestShape content, RequestShape? end = null) =>
        new("update_display_items", "编辑仍有效的同类桌面内容。",
            Object(Field("p_ids", ItemIds), Field("p_content", content), Field("p_ends_at", end ?? End)), variant);

    private static RpcRequest History(string name, string description) =>
        Rpc(name, description, Optional("p_before", Nullable(Time)), Optional("p_id", Nullable(Id)));

    private static RpcRequest Rpc(string name, string description, params RequestField[] fields) => new(name, description, Object(fields));
    private static RequestField Field(string name, RequestShape shape) => new(name, shape);
    private static RequestField Optional(string name, RequestShape shape) => new(name, shape, Optional: true);
    private static RequestShape Text(string sample = "", string? format = null) => new("string", () => JsonValue.Create(sample), Format: format);
    private static RequestShape Formatted(string format, Func<string> sample) => new("string", () => JsonValue.Create(sample()), Format: format);
    private static RequestShape Nullable(RequestShape shape) => shape with { Nullable = true };
    private static DateTimeOffset TomorrowInShanghai() => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).AddDays(1);
    private static RequestShape Flag(bool sample = false, bool exact = false) =>
        new("boolean", () => JsonValue.Create(sample), Values: exact ? [sample] : null);
    private static RequestShape Integer(int sample, int min, int max) => new("integer", () => JsonValue.Create(sample), Minimum: min, Maximum: max);
    private static RequestShape Choices(params string[] values) => new("string", () => JsonValue.Create(values[0]), Values: values);
    private static RequestShape IntChoices(params int[] values) => new("integer", () => JsonValue.Create(values[0]), Values: values.Cast<object>().ToArray());
    private static RequestShape Object(params RequestField[] fields) => new("object", () => null, Fields: fields);
    private static RequestShape ArrayOf(RequestShape items, int min, int? max = null) =>
        new("array", () => new JsonArray(Enumerable.Range(0, min).Select(_ => items.Example()).ToArray()), Items: items, MinItems: min, MaxItems: max);
}
