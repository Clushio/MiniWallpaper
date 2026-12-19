using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace MiniWallpaper.Todo;

internal enum TodoToastDelivery { Sent, Disabled, Unavailable }

internal sealed record TodoToastAction(string Name, Guid Id, long Token, int Delay = 10)
{
    internal static TodoToastAction? Parse(string arguments, string delay)
    {
        if (arguments == "today")
            return new("today", Guid.Empty, 0);
        var parts = arguments.Split('|');
        if (parts.Length != 3 || parts[0] is not ("open" or "snooze" or "complete" or "tomorrow")
            || !Guid.TryParseExact(parts[1], "N", out var id) || id == Guid.Empty
            || !long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var token) || token <= 0)
            return null;
        var minutes = int.TryParse(delay, out var parsed) && TodoOptions.SnoozeMinutes.Contains(parsed) ? parsed : 10;
        return new(parts[0], id, token, minutes);
    }
}

internal sealed class WindowsTodoToast : IDisposable
{
    private const string Dll = "MiniWallpaper.Native.dll";
    private readonly NotificationActivation activation;
    private bool registered;

    internal WindowsTodoToast(Action<TodoToastAction> activate)
    {
        activation = (arguments, delay) =>
        {
            if (TodoToastAction.Parse(arguments, delay) is { } action)
                activate(action);
        };
    }

    internal bool Register()
    {
        if (registered)
            return true;
        try
        {
            if (Environment.ProcessPath is { } path)
            {
                TodoNotificationRegistration.Register(path);
                var result = RegisterNative(path, activation, out var step);
                registered = result >= 0;
                if (!registered)
                    Trace.TraceWarning("MiniWallpaper notification registration step {0} failed ({1:X8}).", step, result);
            }
        }
        catch (Exception error) when (Unavailable(error) || error is UnauthorizedAccessException or SecurityException or IOException)
        {
            Trace.TraceWarning("MiniWallpaper could not register Windows notifications ({0:X8}).", error.HResult);
        }
        return registered;
    }

    internal TodoToastDelivery Show(IReadOnlyList<TodoReminder> reminders, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!registered || reminders.Count == 0)
            return TodoToastDelivery.Unavailable;
        try
        {
            var tag = reminders.Count == 1 ? Tag(reminders[0].Item.Id) : "TodoSummary";
            var result = ShowNative(BuildXml(reminders, now, zone), tag, out var step);
            if (result < 0)
                Trace.TraceWarning("MiniWallpaper notification delivery step {0} failed ({1:X8}).", step, result);
            return result switch
            {
                0 => TodoToastDelivery.Sent,
                1 => TodoToastDelivery.Disabled,
                _ => TodoToastDelivery.Unavailable,
            };
        }
        catch (Exception error) when (Unavailable(error)) { return TodoToastDelivery.Unavailable; }
    }

    internal static string BuildXml(IReadOnlyList<TodoReminder> reminders, DateTimeOffset now, TimeZoneInfo zone)
    {
        var first = reminders[0];
        var summary = reminders.Count > 1;
        string Arguments(string action) => summary ? "today" : $"{action}|{first.Item.Id:N}|{first.Token.ToString(CultureInfo.InvariantCulture)}";
        var title = summary ? TodoReminder.Summary(reminders)
            : first.Overdue ? "已逾期" : first.Snoozed ? "稍后提醒" : now < first.StartsAt ? "即将开始" : "待办已到开始时间";
        var details = summary
            ? string.Join("、", reminders.Take(3).Select(reminder => XmlText(reminder.Item.Draft.Title)))
            : first.Item.Draft.Start is null ? $"{first.Item.Draft.Date:M/d} 全天"
            : $"{TimeZoneInfo.ConvertTime(first.StartsAt, zone):M/d HH:mm}–{TimeZoneInfo.ConvertTime(first.EndsAt, zone):HH:mm}";
        var binding = new XElement("binding", new XAttribute("template", "ToastGeneric"),
            new XElement("text", summary ? title : XmlText(first.Item.Draft.Title)),
            new XElement("text", summary ? details : $"{title}　{details}"));
        XElement Action(string label, string name, string? input = null) =>
            new("action", new XAttribute("content", label), new XAttribute("arguments", Arguments(name)),
                input is null ? null : new XAttribute("hint-inputId", input));
        var actions = new XElement("actions");
        if (!summary)
            actions.Add(new XElement("input", new XAttribute("id", "delay"), new XAttribute("type", "selection"),
                new XAttribute("defaultInput", "10"), TodoOptions.SnoozeMinutes.Select(minutes =>
                    new XElement("selection", new XAttribute("id", minutes), new XAttribute("content", $"{minutes} 分钟")))));
        actions.Add(Action("打开待办", "open"));
        if (!summary)
            actions.Add(Action("稍后提醒", "snooze", "delay"), Action("推迟到明天", "tomorrow"), Action("完成任务", "complete"));
        return new XElement("toast", new XAttribute("launch", Arguments("open")), new XElement("visual", binding), actions)
            .ToString(SaveOptions.DisableFormatting);
    }

    private static string XmlText(string text) => string.Concat(text.EnumerateRunes().Where(rune => rune.Value >= 0x20
        && rune.Value is not (0xFFFE or 0xFFFF)).Select(rune => rune.ToString()));

    internal void Remove(Guid id) { if (registered) RemoveNative(Tag(id)); }
    internal void RemoveSummary() { if (registered) RemoveNative("TodoSummary"); }
    internal void Clear() { if (registered) RemoveNative(""); }

    public void Dispose()
    {
        if (!registered)
            return;
        Clear();
        UnregisterNative();
        registered = false;
    }

    private static string Tag(Guid id) => id.ToString("N")[..16];
    private static bool Unavailable(Exception error) =>
        error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException;

    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate void NotificationActivation([MarshalAs(UnmanagedType.LPWStr)] string arguments, [MarshalAs(UnmanagedType.LPWStr)] string delay);

    [DllImport(Dll, EntryPoint = "MW_RegisterTodoToast", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegisterNative(string path, NotificationActivation activation, out int failedStep);

    [DllImport(Dll, EntryPoint = "MW_UnregisterTodoToast", ExactSpelling = true)]
    private static extern void UnregisterNative();

    [DllImport(Dll, EntryPoint = "MW_ShowTodoToast", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int ShowNative(string xml, string tag, out int failedStep);

    [DllImport(Dll, EntryPoint = "MW_RemoveTodoToast", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void RemoveNative(string tag);
}
