using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Broadcast.Core;
using static Broadcast.Core.RelayText;

namespace Broadcast.Classroom;

internal sealed class RequestForm(Action<JsonObject> changed)
{
    public Control Build(RpcRequest operation, string json)
    {
        var root = JsonNode.Parse(operation.Parse(json).GetRawText())!.AsObject();
        return Fields(operation.Arguments, root, () => changed(root));
    }

    private static StackPanel Fields(RequestShape shape, JsonObject data, Action update)
    {
        var panel = new StackPanel { Spacing = 12 };
        if (shape.Fields!.Length == 0)
            panel.Children.Add(new TextBlock { Text = L("此请求无需填写参数。"), TextWrapping = TextWrapping.Wrap });
        foreach (var field in shape.Fields)
        {
            var key = field.Name;
            var spec = field.Shape;
            var title = key.StartsWith("p_") ? key[2..] : key;
            title = title.Replace('_', ' ');
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            heading.Children.Add(new TextBlock
            {
                Text = title + (spec.Format is null ? "" : $" · {spec.Format}"),
                FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center
            });
            var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var include = new CheckBox { Content = L("包含"), IsChecked = data.ContainsKey(key) };
            var empty = new CheckBox { Content = "null", IsChecked = spec.Nullable && data[key] is null };
            if (field.Optional) heading.Children.Add(include);
            if (spec.Nullable) heading.Children.Add(empty);
            var value = data[key];
            void Apply()
            {
                empty.IsEnabled = include.IsChecked == true;
                host.IsVisible = empty.IsEnabled && empty.IsChecked != true;
                if (!empty.IsEnabled) data.Remove(key);
                else if (!host.IsVisible) data[key] = null;
                else
                {
                    value ??= spec.Example();
                    data[key] = value;
                    host.Content ??= Input(key, spec, value!, next => { value = data[key] = next; update(); }, update);
                }
            }
            Apply();
            include.IsCheckedChanged += (_, _) => { Apply(); update(); };
            empty.IsCheckedChanged += (_, _) => { Apply(); update(); };
            panel.Children.Add(new StackPanel { Spacing = 4, Children = { heading, host } });
        }
        return panel;
    }

    private static Control Input(string name, RequestShape spec, JsonNode value, Action<JsonNode> set, Action update)
    {
        if (spec.Fields is not null)
            return new Border { Padding = new Thickness(14, 0, 0, 0), Child = Fields(spec, value.AsObject(), update) };
        if (spec.Items is not null)
        {
            var items = value.AsArray();
            var rows = new StackPanel { Spacing = 6 };
            void Render()
            {
                rows.Children.Clear();
                for (int i = 0; i < items.Count; i++)
                {
                    int index = i;
                    var row = new DockPanel { LastChildFill = true };
                    var remove = new Button { Content = "−", Margin = new Thickness(6, 0, 0, 0), IsEnabled = items.Count > spec.MinItems };
                    AutomationProperties.SetName(remove, L("移除第 {0} 项", i + 1));
                    remove.Click += (_, _) => { items.RemoveAt(index); Render(); update(); };
                    DockPanel.SetDock(remove, Dock.Right);
                    if (spec.MaxItems != spec.MinItems) row.Children.Add(remove);
                    row.Children.Add(new TextBlock { Text = $"{i + 1}.", Width = 28, Margin = new Thickness(0, 6, 0, 0) });
                    row.Children.Add(Input($"{name}[{i}]", spec.Items, items[i]!, next => { items[index] = next; update(); }, update));
                    rows.Children.Add(row);
                }
                if (spec.MaxItems is null || items.Count < spec.MaxItems)
                {
                    var add = new Button { Content = L("＋ 添加一项") };
                    add.Click += (_, _) => { items.Add(spec.Items.Example()); Render(); update(); };
                    rows.Children.Add(add);
                }
            }
            Render();
            return rows;
        }
        if (spec.Values is { } options)
        {
            var choice = new ComboBox
            {
                ItemsSource = options, SelectedItem = options.Single(o => JsonSerializer.Serialize(o) == value.ToJsonString()),
                IsEnabled = options.Length > 1, HorizontalAlignment = HorizontalAlignment.Stretch
            };
            choice.SelectionChanged += (_, _) => { if (choice.SelectedItem is { } item) set(JsonSerializer.SerializeToNode(item)!); };
            AutomationProperties.SetName(choice, name);
            return choice;
        }
        if (spec.Type == "boolean")
        {
            var flag = new ToggleSwitch { IsChecked = value.GetValue<bool>(), OnContent = "true", OffContent = "false" };
            flag.IsCheckedChanged += (_, _) => set(JsonValue.Create(flag.IsChecked == true));
            AutomationProperties.SetName(flag, name);
            return flag;
        }
        var input = new TextBox
        {
            Text = value.ToString(), TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = name is "p_body" or "text",
            Watermark = spec.Minimum is null ? name : $"{spec.Minimum} – {spec.Maximum}"
        };
        input.TextChanging += (_, _) =>
        {
            var text = input.Text ?? "";
            if (spec.Type == "integer" && int.TryParse(text, out var number)) set(JsonValue.Create(number));
            else set(JsonValue.Create(text));
        };
        AutomationProperties.SetName(input, name);
        return input;
    }
}
