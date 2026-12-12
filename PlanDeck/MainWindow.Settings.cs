using System.Windows;
using System.Windows.Controls;
using PlanDeck.Services;

namespace PlanDeck;

/// <summary>The Settings page: reminders, the calendar, Quick add's key, importing from Google, and this PC.</summary>
internal sealed partial class MainWindow
{
    private UIElement SettingsPage()
    {
        var page = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        var s = Store.Current;

        // reminders
        var remind = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = EventDialog.RemindChoices.Select(m => Text.Remind(m, false)).ToList() };
        Ui.AutomationName(remind, "Reminder for new events");
        remind.SelectedIndex = Math.Max(0, Array.IndexOf(EventDialog.RemindChoices, s.DefaultRemind));
        remind.SelectionChanged += (_, _) => { if (remind.SelectedIndex >= 0) Store.Update(x => x.DefaultRemind = EventDialog.RemindChoices[remind.SelectedIndex]); };
        var sound = Ui.Switch("Play a sound with reminders", s.ReminderSound, v => Store.Update(x => x.ReminderSound = v));
        sound.Margin = new Thickness(0, 14, 0, 0);
        var test = new Button { Content = "Show a test reminder", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        Ui.AutomationName(test, "Show a test reminder");
        test.Click += (_, _) => ReminderWindow.Show(new Reminder("test", "This is how a reminder looks", "Today " + Text.Time(DateTime.Now) + "  ·  a test", null, null, DateTime.Now));
        var reminders = new StackPanel();
        reminders.Children.Add(Ui.Muted("New events start with this reminder (you can change it per event):", 12.5, new Thickness(0, 0, 0, 6)));
        reminders.Children.Add(remind);
        reminders.Children.Add(sound);
        reminders.Children.Add(test);
        page.Children.Add(Ui.Card("Reminders", "Reminders pop up in the bottom right corner while PlanDeck runs in the tray, with Snooze and Done. Those that came due while it was off show when it starts (up to a day back).", reminders));

        // the phone app
        page.Children.Add(Ui.Card("Phone app", "PlanDeck for Android shows your notes, tasks and calendar on the phone, with widgets and reminders there too. It keeps a copy, so it works away from home; what you change on it comes here the next time the phone is on the same Wi-Fi as this PC. The connection is encrypted and only works on your home network.", PhoneCard()));

        // calendar
        var monday = Ui.Switch("Weeks start on Monday", s.MondayFirst, v => { Store.Update(x => x.MondayFirst = v); });
        var holidays = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = Holidays.Countries.Select(c => c.Name).ToList() };
        Ui.AutomationName(holidays, "Public holidays");
        holidays.SelectedIndex = Math.Max(0, Array.FindIndex(Holidays.Countries, c => c.Code == s.Holidays));
        holidays.SelectionChanged += (_, _) =>
        {
            if (holidays.SelectedIndex < 0) return;
            var code = Holidays.Countries[holidays.SelectedIndex].Code;
            Store.Update(x => x.Holidays = code);
            Holidays.Country = code;
        };
        var calendar = new StackPanel();
        calendar.Children.Add(monday);
        calendar.Children.Add(Ui.Muted("Public holidays shown in the calendar (national ones, worked out on this PC):", 12.5, new Thickness(0, 14, 0, 6)));
        calendar.Children.Add(holidays);
        page.Children.Add(Ui.Card("Calendar", "How the month is laid out, and the holidays it shows.", calendar));

        // morning summary
        var morningTime = new TimeBox(QuickParse.Time(s.MorningTime) ?? new TimeOnly(8, 0), "Morning summary time") { Margin = new Thickness(12, 0, 0, 0), IsEnabled = s.MorningSummary };
        morningTime.Changed += () => Store.Update(x => { x.MorningTime = morningTime.Time.ToString("HH:mm"); x.MorningShown = null; });
        var morningOn = Ui.Switch("Show the day ahead at", s.MorningSummary, v => { Store.Update(x => x.MorningSummary = v); morningTime.IsEnabled = v; });
        var morningRow = new StackPanel { Orientation = Orientation.Horizontal };
        morningRow.Children.Add(morningOn);
        morningRow.Children.Add(morningTime);
        var morningTest = new Button { Content = "Show it now", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) };
        Ui.AutomationName(morningTest, "Show the morning summary now");
        morningTest.Click += (_, _) =>
        {
            var (title, detail) = App.Summary(DateTime.Now);
            ReminderWindow.Show(new Reminder("summary|test", title, detail, null, null, DateTime.Now));
        };
        var morning = new StackPanel();
        morning.Children.Add(morningRow);
        morning.Children.Add(morningTest);
        page.Children.Add(Ui.Card("Morning summary", "Once a day, a card with today's events and the tasks due (overdue ones too). If the PC is off at that time, it shows when PlanDeck starts within three hours after it.", morning));

        // quick add
        var keyNote = Ui.Muted("", 12.5, new Thickness(0, 8, 0, 0));
        void ShowKeyState(string name)
        {
            var off = name == "Off";
            var works = off || App.HotkeyWorks;
            keyNote.Text = off ? "Quick add is only in the tray menu." : works ? $"Press {name} in any app." : $"Another app already uses {name}: pick another.";
            keyNote.Foreground = works ? Ui.R("Muted") : Ui.R("Danger");
        }
        var key = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = Hotkey.Choices.Select(c => c.Name).ToList() };
        Ui.AutomationName(key, "Quick add key");
        key.SelectedItem = Hotkey.Choices.Any(c => c.Name == s.QuickKey) ? s.QuickKey : "Off";
        key.SelectionChanged += (_, _) =>
        {
            if (key.SelectedItem is not string name) return;
            Store.Update(x => x.QuickKey = name);
            App.SetHotkey(name);
            ShowKeyState(name);
        };
        ShowKeyState((string)key.SelectedItem);
        var quick = new StackPanel();
        quick.Children.Add(key);
        quick.Children.Add(keyNote);
        page.Children.Add(Ui.Card("Quick add", "A small box over any app to jot down a task, a note or an event. Write the day and time in plain words (\"dentist tomorrow 3pm\"); Tab switches between task, note and event; Enter saves, Esc closes.", quick));

        // importing
        var import = new Button { Content = "Import a calendar file…", HorizontalAlignment = HorizontalAlignment.Left };
        Ui.AutomationName(import, "Import a calendar file");
        import.Click += (_, _) => ImportCalendar();
        page.Children.Add(Ui.Card("Bring your Google Calendar over",
            "On calendar.google.com (once, while online): the gear › Settings › Import & export › Export. It downloads a .zip with your calendars; pick it here. Importing the same file again updates the events instead of doubling them. Sticky Notes and Microsoft To Do keep their notes and tasks in your Microsoft account, not on this PC, so they can't be brought over from here.",
            import));

        // this PC
        var startup = Ui.Switch("Start PlanDeck with Windows (in the tray)", App.StartsWithWindows, v => App.StartsWithWindows = v);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        var data = new Button { Content = "Open the data folder" };
        data.Click += (_, _) => OpenFolder(Paths.Data);
        var backups = new Button { Content = "Open the backups", Margin = new Thickness(8, 0, 0, 0) };
        backups.Click += (_, _) => OpenFolder(Paths.Backups);
        buttons.Children.Add(data);
        buttons.Children.Add(backups);
        var pc = new StackPanel();
        pc.Children.Add(startup);
        pc.Children.Add(buttons);
        page.Children.Add(Ui.Card("Updates", "New versions of PlanDeck, from its GitHub page.", DeckUpdates.UpdatesPanel.Create(this)));
        page.Children.Add(Ui.Card("This PC", "Everything is saved in one file (plan.json) in PlanDeck's data folder, and a copy of it is kept each day for two weeks in backups. Nothing is sent anywhere (only Settings › Updates asks GitHub for new versions). Reminders only come while PlanDeck runs, so it's best started with Windows.", pc));

        var keys = Ui.Muted("Ctrl+1 Today  ·  Ctrl+2 Calendar  ·  Ctrl+3 Tasks  ·  Ctrl+4 Notes  ·  Ctrl+N new (task, event or note, by page)  ·  Ctrl+F search notes", 12.5);
        page.Children.Add(Ui.Card("Keys", "In the window:", keys));
        return Page("Settings", page);
    }

    /// <summary>The paired phones (with Remove) and "Pair a phone".</summary>
    private UIElement PhoneCard()
    {
        var panel = new StackPanel();
        var phones = Phone.Phones.All();
        if (!Phone.Server.Running)
            panel.Children.Add(Ui.Muted("The phone connection couldn't start: another program may be using port " + Phone.Protocol.Port + ".", 12.5, new Thickness(0, 0, 0, 8)));
        foreach (var p in phones)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var remove = Ui.SmallButton("Remove", "Remove phone " + p.Name);
            var id = p.Id;
            remove.Click += (_, _) =>
            {
                if (!Dialog.Confirm(this, "Remove this phone?", $"{p.Name} won't be able to see or change your plan until it's paired again.", "Remove")) return;
                Phone.Phones.Remove(id);
                Redraw();
            };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var text = new StackPanel();
            text.Children.Add(Ui.IconText("\uE8EA", p.Name, null, 13.5));
            var seen = p.LastSeenUtc is { } s ? "last seen " + Text.Day(DateOnly.FromDateTime(s.ToLocalTime()), DateTime.Now).ToLowerInvariant() + " " + Text.Time(s.ToLocalTime()) : "not seen yet";
            text.Children.Add(Ui.Muted($"Paired {p.PairedUtc.ToLocalTime():d MMM yyyy}  ·  {seen}", 12, new Thickness(22, 2, 0, 0)));
            row.Children.Add(text);
            panel.Children.Add(row);
        }
        if (phones.Count == 0) panel.Children.Add(Ui.Muted("No phone is paired yet.", 12.5, new Thickness(0, 0, 0, 8)));
        var pair = new Button { Content = "Pair a phone", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Style = Ui.S("AccentButton") };
        Ui.AutomationName(pair, "Pair a phone");
        pair.Click += (_, _) =>
        {
            new PairPhoneWindow(this).ShowDialog();
            Redraw();
        };
        panel.Children.Add(pair);
        return panel;
    }
}
