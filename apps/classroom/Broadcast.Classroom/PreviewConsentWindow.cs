using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Broadcast.Core;

namespace Broadcast.Classroom;

internal sealed class PreviewConsentWindow : Window
{
    private static readonly PreviewMode?[] Modes = [null, PreviewMode.Live, PreviewMode.File, PreviewMode.Folder, PreviewMode.Decline, PreviewMode.Ignore];

    private readonly PreviewUploader _preview;
    private readonly PreviewPreferences? _preferences;
    private readonly Action<PreviewChoice?> _saveDefault;
    private readonly Func<bool> _online;
    private readonly Func<bool, Task<string?>> _pickPath;
    private readonly ComboBox _mode = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _source = Text();
    private readonly TextBlock _defaultMessage = Text();
    private readonly Button _pickDefault = new();
    private readonly Button _applyDefault = new() { Content = L("保存默认选项") };
    private readonly Expander _defaultSettings;
    private readonly TextBlock _status = Text();
    private readonly TextBlock _currentSource = Text();
    private readonly TextBlock _activity = Text();
    private readonly TextBlock _feedback = Text();
    private readonly WrapPanel _actions = new() { ItemSpacing = 10, LineSpacing = 8 };
    private PreviewChoice? _savedDefault;
    private string? _draftFile;
    private string? _draftFolder;
    private PreviewStatus _current = new(null);
    private bool _automaticPrompt;
    private bool _pickerOpen;
    private bool _closed;
    private bool _closingWithChoice;

    public PreviewConsentWindow(PreviewUploader preview, PreviewPreferences? preferences, bool prompt, Action<PreviewChoice?> saveDefault,
        Func<bool>? online = null, Func<bool, Task<string?>>? pickPath = null)
    {
        _preview = preview;
        _preferences = preferences;
        _saveDefault = saveDefault;
        _online = online ?? (() => true);
        _pickPath = pickPath ?? OpenPickerAsync;
        _automaticPrompt = prompt;
        Title = L("Campus Relay — 屏幕预览与隐私");
        Width = 620;
        MinWidth = 400;
        MaxHeight = 640;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = prompt;
        FontFamily = ClassroomWindow.Font;

        _feedback.Foreground = Brush.Parse("#B42318");
        _mode.ItemsSource = Modes.Select(PreviewPreferences.Label).ToArray();
        AutomationProperties.SetName(_mode, L("默认屏幕预览选项"));
        _savedDefault = preferences?.DefaultChoice;
        _draftFile = _savedDefault is { Mode: PreviewMode.File } file ? file.Path : null;
        _draftFolder = _savedDefault is { Mode: PreviewMode.Folder } folder ? folder.Path : null;
        _mode.SelectedIndex = Math.Max(0, Array.IndexOf(Modes, _savedDefault?.Mode));
        _mode.SelectionChanged += (_, _) =>
        {
            ShowText(_defaultMessage, null);
            RefreshDefaultActions();
        };
        _pickDefault.Click += async (_, _) => await PickDefaultAsync();
        _applyDefault.Click += (_, _) => SaveDefault();
        _defaultSettings = new Expander
        {
            Header = L("默认屏幕预览选项"), IsExpanded = !prompt,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Margin = new Thickness(0, 8, 0, 0), Spacing = 8,
                Children =
                {
                    Text(L("默认选项从下次请求起生效。自动共享实时屏幕时，画面可能包含其他软件窗口。")),
                    Text(L("绑定教室后，可以设置默认屏幕预览选项。"), visible: preferences is null),
                    _mode, _source, _pickDefault, _applyDefault, _defaultMessage,
                },
            },
        };
        ShowText(_defaultMessage, null);
        RefreshDefaultActions();
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(28), Spacing = 16,
                Children =
                {
                    new TextBlock { Text = L("屏幕预览与隐私"), FontSize = 23, FontWeight = FontWeight.SemiBold },
                    new StackPanel
                    {
                        Spacing = 8,
                        Children =
                        {
                            new TextBlock { Text = L("本次预览请求"), FontWeight = FontWeight.SemiBold },
                            _status, _currentSource, _activity, _actions, _feedback,
                        },
                    },
                    _defaultSettings,
                    Text(L("停止共享后，教师端可能仍显示上一次上传的画面。")),
                },
            },
        };
        Closed += (_, _) =>
        {
            _closed = true;
            if (!_closingWithChoice && _current is { Request: { } request, Choice: null } &&
                _preview.Status is { Choice: null } status && status.Request == request)
                Select(request, new(PreviewMode.Ignore), close: false);
        };
        Update(preview.Status);
    }

    public void Update(PreviewStatus status)
    {
        if (_closed) return;
        var previous = _current;
        _current = status;
        if (_automaticPrompt && previous.Request is not null && status.Request is null)
        {
            Close();
            return;
        }

        var source = status.Choice;
        var sharing = source is { Shares: true };
        _status.Text = status.Request is not { } request
            ? L("当前没有屏幕预览请求。收到课间请求时，可选择实时屏幕、图片或视频。")
            : source is null
                ? L("{0} 班\n{1}", request.Classroom, L("学校请求在本次课间查看预览。请选择是否分享以及分享来源。"))
                : L("{0} 班", request.Classroom);
        var label = sharing ? PreviewSource.Label(source) : null;
        if (label is not null && source?.Path is { } path)
            label = L("{0}（{1}）", label, Path.GetFileName(Path.TrimEndingDirectorySeparator(path)));
        var online = _online();
        ShowText(_currentSource, label);
        ShowText(_activity, status.Request is not null && source is not null ? PreviewSource.Activity(status, online) : null);
        _activity.Foreground = sharing && online && status.Error is not null ? Brush.Parse("#B42318") : Foreground;

        if (previous.Request != status.Request || previous.Choice != status.Choice)
        {
            ShowText(_feedback, null);
            BuildRequestActions();
        }
        _actions.IsVisible = _actions.Children.Count > 0;
    }

    private void BuildRequestActions()
    {
        _actions.Children.Clear();
        if (_current.Request is not { } request) return;
        if (_current.Choice is { Shares: true })
        {
            Add(L("停止共享"), () => Select(request, new(PreviewMode.Decline), close: false));
            return;
        }

        Add(L("允许实时屏幕"), () => Select(request, new(PreviewMode.Live)));
        Add(L("选择图片或视频"), async () => await PickForRequestAsync(request, folder: false));
        Add(L("选择文件夹"), async () => await PickForRequestAsync(request, folder: true));
        if (_current.Choice?.Mode != PreviewMode.Decline)
            Add(L("拒绝"), () => Select(request, new(PreviewMode.Decline)));
        if (_current.Choice?.Mode != PreviewMode.Ignore)
            Add(L("忽略"), () => Select(request, new(PreviewMode.Ignore)));
    }

    private PreviewMode? SelectedMode => _mode.SelectedIndex < 0 ? null : Modes[_mode.SelectedIndex];

    private PreviewChoice? DraftChoice => SelectedMode is { } mode
        ? new(mode, mode switch { PreviewMode.File => _draftFile, PreviewMode.Folder => _draftFolder, _ => null })
        : null;

    public void ShowDefaults()
    {
        _automaticPrompt = false;
        Topmost = false;
        _defaultSettings.IsExpanded = true;
        RefreshDefaultActions();
    }

    public void CloseForReceiverStop()
    {
        _closingWithChoice = true;
        Close();
    }

    private void RefreshDefaultActions()
    {
        var draft = DraftChoice;
        var media = draft?.Mode is PreviewMode.File or PreviewMode.Folder;
        var path = draft?.Path;
        var available = !media || (draft?.Mode == PreviewMode.Folder ? Directory.Exists(path) : File.Exists(path));
        _mode.IsEnabled = !_pickerOpen;
        _mode.IsVisible = _preferences is not null;
        var source = path is null ? L("尚未选择媒体来源。") : path;
        if (path is not null && !available) source += "\n" + L("所选媒体不可用。请重新选择。");
        ShowText(_source, media ? source : null);
        _pickDefault.IsVisible = media;
        _pickDefault.IsEnabled = !_pickerOpen;
        _pickDefault.Content = draft?.Mode == PreviewMode.Folder ? L("选择默认媒体文件夹") : L("选择默认媒体文件");
        _applyDefault.IsVisible = _preferences is not null;
        _applyDefault.IsEnabled = !_pickerOpen && _preferences is not null && draft != _savedDefault && available;
    }

    private async Task PickDefaultAsync()
    {
        var mode = SelectedMode;
        var path = await PickAsync(folder: mode == PreviewMode.Folder, _defaultMessage);
        if (path is null || SelectedMode != mode) return;
        if (mode == PreviewMode.File) _draftFile = path;
        else if (mode == PreviewMode.Folder) _draftFolder = path;
        RefreshDefaultActions();
    }

    private void SaveDefault()
    {
        var choice = DraftChoice;
        try
        {
            _saveDefault(choice);
            _savedDefault = choice;
            RefreshDefaultActions();
            ShowText(_defaultMessage, L("已保存。下次请求将使用此选项。"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RefreshDefaultActions();
            ShowText(_defaultMessage, L("无法保存默认选项。请检查媒体来源和本机文件权限。"));
        }
    }

    private async Task PickForRequestAsync(PreviewRequest request, bool folder)
    {
        var before = _preview.Status;
        var path = await PickAsync(folder, _feedback);
        if (path is null) return;
        var current = _preview.Status;
        if (current.Request == request && current.Choice == before.Choice)
            Select(request, new(folder ? PreviewMode.Folder : PreviewMode.File, path));
    }

    private async Task<string?> PickAsync(bool folder, TextBlock feedback)
    {
        if (_closed || _pickerOpen) return null;
        _pickerOpen = true;
        Topmost = false;
        _actions.IsEnabled = false;
        RefreshDefaultActions();
        ShowText(feedback, null);
        try
        {
            var path = await _pickPath(folder);
            if (_closed || path is null) return null;
            if (Path.IsPathFullyQualified(path) &&
                (folder ? Directory.Exists(path) : PreviewSource.Supports(path) && File.Exists(path)))
                return path;
            ShowText(feedback, L("请选择支持的本机图片、视频或文件夹。"));
        }
        catch (Exception e)
        {
            if (!_closed)
            {
                LocalState.Log(e);
                ShowText(feedback, L("无法打开媒体选择器。"));
            }
        }
        finally
        {
            if (!_closed)
            {
                _pickerOpen = false;
                Topmost = _automaticPrompt;
                _actions.IsEnabled = true;
                RefreshDefaultActions();
            }
        }
        return null;
    }

    private async Task<string?> OpenPickerAsync(bool folder)
    {
        using IStorageItem? item = folder
            ? (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L("选择预览媒体文件夹") })).FirstOrDefault()
            : (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L("选择预览图片或视频"),
                FileTypeFilter = [new FilePickerFileType(L("图片与视频")) { Patterns = PreviewSource.Patterns }],
            })).FirstOrDefault();
        return item?.TryGetLocalPath();
    }

    private void Select(PreviewRequest request, PreviewChoice choice, bool close = true)
    {
        if (_preview.Status.Request != request) return;
        if (!choice.Shares) _preview.SetChoice(request, choice);
        try { _preferences?.Remember(request, choice); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Update(_preview.Status);
            ShowText(_feedback, L("无法保存本次选择。请检查当前 Windows 账户的文件权限。"));
            return;
        }
        if (close && _automaticPrompt)
        {
            _closingWithChoice = true;
            Close();
        }
        if (choice.Shares) _preview.SetChoice(request, choice);
        Update(_preview.Status);
    }

    private void Add(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(16, 11) };
        button.Click += (_, _) => action();
        _actions.Children.Add(button);
    }

    private static void ShowText(TextBlock block, string? text)
    {
        block.Text = text;
        block.IsVisible = !string.IsNullOrEmpty(text);
    }

    private static TextBlock Text(string? text = null, bool visible = true) => new()
    {
        Text = text, IsVisible = visible, FontSize = 14, TextWrapping = TextWrapping.Wrap,
    };
}
