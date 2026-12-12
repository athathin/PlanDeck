using System.Windows;
using System.Windows.Controls;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>
/// The Tasks page: one list at a time (or All, Important, Planned), an "Add a task" box, the open tasks, and the completed
/// ones folded away under them.
/// </summary>
internal sealed partial class MainWindow
{
    private const string SmartAll = "*all", SmartImportant = "*important", SmartPlanned = "*planned";
    private string _taskList = "";
    private bool _showCompleted;

    private UIElement TasksPage()
    {
        var data = Plan.Data;
        if (_taskList.Length == 0 || (!_taskList.StartsWith('*') && Plan.List(_taskList) is null)) _taskList = data.Lists[0].Id;
        Store.Update(s => s.TaskList = _taskList);
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var list = Plan.List(_taskList);
        var title = _taskList switch
        {
            SmartAll => "All tasks",
            SmartImportant => "Important",
            SmartPlanned => "Planned",
            _ => list!.Name
        };
        bool Belongs(TaskItem t) => _taskList switch
        {
            SmartAll => true,
            SmartImportant => t.Important,
            SmartPlanned => t.Due is not null,
            _ => t.ListId == _taskList
        };

        var panel = new StackPanel { MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Stretch };
        var addTo = list?.Id ?? data.Lists[0].Id;
        panel.Children.Add(AddTaskBox(
            list is null ? (_taskList == SmartPlanned ? "Add a task due today" : "Add a task to " + data.Lists[0].Name) : "Add a task",
            _taskList == SmartPlanned ? today : null, addTo, important: _taskList == SmartImportant));
        panel.Children.Add(Ui.Muted("Tip: write a day or time in it, like \"pay rent friday\" or \"call Nick tomorrow 5pm\" (a time sets a reminder).", 12, new Thickness(4, 2, 0, 10)));

        var open = data.Tasks.Where(t => !t.Done && Belongs(t)).ToList();
        if (open.Count == 0) panel.Children.Add(Rows.Empty(_taskList == SmartImportant ? "Star a task to see it here." : "Nothing to do here."));
        if (_taskList == SmartPlanned)
        {
            foreach (var g in open.OrderBy(t => t.Due).ThenBy(t => t.RemindAt).GroupBy(t => t.Due < today ? "Overdue" : Text.Day(t.Due!.Value, now)))
            {
                panel.Children.Add(Section(g.Key, g.Key == "Overdue" ? Ui.R("Danger") : null));
                foreach (var t in g) panel.Children.Add(Rows.Task(t, now, () => OpenTask(t)));
            }
        }
        else if (_taskList == SmartAll)
        {
            foreach (var l in data.Lists)
            {
                var inList = open.Where(t => t.ListId == l.Id).ToList();
                if (inList.Count == 0) continue;
                panel.Children.Add(Section(l.Name));
                foreach (var t in Ordered(inList)) panel.Children.Add(Rows.Task(t, now, () => OpenTask(t), showList: false));
            }
        }
        else
        {
            foreach (var t in Ordered(open)) panel.Children.Add(Rows.Task(t, now, () => OpenTask(t), showList: list is null));
        }

        var done = data.Tasks.Where(t => t.Done && Belongs(t)).OrderByDescending(t => t.DoneAt).ToList();
        if (done.Count > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 8) };
            var toggle = new Button { Content = Ui.IconText(_showCompleted ? "" : "", $"Completed  {done.Count}", Ui.R("Muted"), 13), Padding = new Thickness(8, 5, 10, 5), Background = System.Windows.Media.Brushes.Transparent };
            Ui.AutomationName(toggle, _showCompleted ? "Hide completed" : "Show completed");
            toggle.Click += (_, _) => { _showCompleted = !_showCompleted; Redraw(); };
            row.Children.Add(toggle);
            if (_showCompleted)
            {
                var clear = Ui.SmallButton("Delete completed", "Delete completed");
                clear.Click += (_, _) =>
                {
                    if (!Dialog.Confirm(this, "Delete the completed tasks?", $"{done.Count} completed {(done.Count == 1 ? "task" : "tasks")} in {title} will be gone for good.", "Delete")) return;
                    var ids = done.Select(t => t.Id).ToHashSet();
                    Plan.Change(d => d.Tasks.RemoveAll(t => ids.Contains(t.Id)));
                };
                clear.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(clear);
            }
            panel.Children.Add(row);
            if (_showCompleted)
                foreach (var t in done.Take(200)) panel.Children.Add(Rows.Task(t, now, () => OpenTask(t), showList: list is null));
        }

        var buttons = new List<UIElement>();
        if (list is not null)
        {
            var more = Ui.IconButton("", "List options", () => { });
            more.ContextMenu = ListMenu(list.Id);
            more.Click += (_, _) => { more.ContextMenu.PlacementTarget = more; more.ContextMenu.IsOpen = true; };
            buttons.Add(more);
        }
        return Page(title, panel, true, [.. buttons]);
    }

    /// <summary>Starred first, then by due day (none last), then oldest first.</summary>
    private static IEnumerable<TaskItem> Ordered(IEnumerable<TaskItem> tasks) =>
        tasks.OrderByDescending(t => t.Important).ThenBy(t => t.Due ?? DateOnly.MaxValue).ThenBy(t => t.Created);

    private void OpenTask(TaskItem t) => TaskDialog.Edit(this, t);

    private ContextMenu ListMenu(string id)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Ui.Item("Rename list", () => RenameList(id), glyph: ""));
        menu.Items.Add(Ui.Item("Delete list", () => DeleteList(id), glyph: ""));
        return menu;
    }

    private void NewList()
    {
        if (Dialog.Ask(this, "New list", "A name for the list (Shopping, Work, Home…).", "", "Create") is not { } name) return;
        var list = new TaskList { Name = name };
        Plan.Change(d => d.Lists.Add(list));
        _taskList = list.Id;
        Go("Tasks");
    }

    private void RenameList(string id)
    {
        if (Plan.List(id) is not { } list) return;
        if (Dialog.Ask(this, "Rename list", "The list's new name.", list.Name, "Rename") is not { } name) return;
        Plan.Change(_ => list.Name = name);
    }

    private void DeleteList(string id)
    {
        if (Plan.List(id) is not { } list) return;
        if (Plan.Data.Lists.Count == 1)
        {
            Dialog.Tell(this, "This is the only list", "There has to be at least one list. Rename it instead, or make another list first.");
            return;
        }
        var count = Plan.Data.Tasks.Count(t => t.ListId == id);
        if (!Dialog.Confirm(this, "Delete this list?", count == 0 ? $"\"{list.Name}\" will be gone." : $"\"{list.Name}\" and its {count} {(count == 1 ? "task" : "tasks")} will be gone for good.", "Delete")) return;
        Plan.Change(d =>
        {
            d.Lists.Remove(list);
            d.Tasks.RemoveAll(t => t.ListId == id);
        });
        if (_taskList == id) _taskList = Plan.Data.Lists[0].Id;
        Redraw();
    }
}
