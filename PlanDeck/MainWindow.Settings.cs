using System.Windows;
using System.Windows.Controls;
using PlanDeck.Services;
using K = DeckUpdates.SettingsKit;

namespace PlanDeck;

/// <summary>Settings sections: General (start, Quick add, data), Reminders, Calendar and the phone app.</summary>
internal sealed partial class MainWindow
{
    /// <summary>The settings window (the same in every Deck app).</summary>
    public void ShowSettings() => K.Show(this, null,
        new DeckUpdates.SettingsSection("General", "\uE713", GeneralSettings),
        new DeckUpdates.SettingsSection("Reminders", "\uEA8F", ReminderSettings),
        new DeckUpdates.SettingsSection("Calendar", "\uE787", CalendarSettings),
        new DeckUpdates.SettingsSection("Phone", "\uE8EA", () => K.Stack(K.Heading("Phone app", first: true),
            K.Card("PlanDeck for Android", "It shows your notes, tasks and calendar on the phone, with widgets and reminders there too. It keeps a copy, so it works away from home; what you change on it comes here the next time the phone is on the same Wi-Fi as this PC. The connection is encrypted and only works on your home network.", PhoneCard()))));

    private UIElement GeneralSettings()
    {
        var s = Store.Current;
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
        var folders = new WrapPanel();
        folders.Children.Add(K.CardButton("Open the data folder", () => OpenFolder(Paths.Data)));
        var backups = K.CardButton("Open the backups", () => OpenFolder(Paths.Backups));
        backups.Margin = new Thickness(8, 0, 0, 0);
        folders.Children.Add(backups);
        return K.Stack(
            K.Heading("Starting PlanDeck", first: true),
            K.Switch("Start PlanDeck with Windows (in the tray)", "Reminders only come while PlanDeck runs, so it's best started with Windows.", App.StartsWithWindows, v => App.StartsWithWindows = v),
            K.Heading("Quick add"),
            K.Card("Quick add key", "A small box over any app to jot down a task, a note or an event. Write the day and time in plain words (\"dentist tomorrow 3pm\"); Tab switches between task, note and event; Enter saves, Esc closes.", quick),
            K.Card("Keys in the window", "Ctrl+1 Today  ·  Ctrl+2 Calendar  ·  Ctrl+3 Tasks  ·  Ctrl+4 Notes  ·  Ctrl+N new (task, event or note, by page)  ·  Ctrl+F search notes"),
            K.Heading("Your plan"),
            K.Card("Data and backups", "Everything is saved in one file (plan.json) in PlanDeck's data folder, and a copy of it is kept each day for two weeks in backups. Nothing is sent anywhere (only updates come from GitHub).", folders));
    }

    private UIElement ReminderSettings()
    {
        var s = Store.Current;
        var remind = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = EventDialog.RemindChoices.Select(m => Text.Remind(m, false)).ToList() };
        Ui.AutomationName(remind, "Reminder for new events");
        remind.SelectedIndex = Math.Max(0, Array.IndexOf(EventDialog.RemindChoices, s.DefaultRemind));
        remind.SelectionChanged += (_, _) => { if (remind.SelectedIndex >= 0) Store.Update(x => x.DefaultRemind = EventDialog.RemindChoices[remind.SelectedIndex]); };
        var test = new Button { Content = "Show a test reminder", HorizontalAlignment = HorizontalAlignment.Left };
        Ui.AutomationName(test, "Show a test reminder");
        test.Click += (_, _) => ReminderWindow.Show(new Reminder("test", "This is how a reminder looks", "Today " + Text.Time(DateTime.Now) + "  ·  a test", null, null, DateTime.Now));
        var morningTime = new TimeBox(QuickParse.Time(s.MorningTime) ?? new TimeOnly(8, 0), "Morning summary time") { Margin = new Thickness(12, 0, 0, 0), IsEnabled = s.MorningSummary };
        morningTime.Changed += () => Store.Update(x => { x.MorningTime = morningTime.Time.ToString("HH:mm"); x.MorningShown = null; });
        var morningOn = Ui.Switch("Show the day ahead at", s.MorningSummary, v => { Store.Update(x => x.MorningSummary = v); morningTime.IsEnabled = v; });
        var morningRow = new StackPanel { Orientation = Orientation.Horizontal };
        morningRow.Children.Add(morningOn);
        morningRow.Children.Add(morningTime);
        var morningTest = new Button { Content = "Show it now", HorizontalAlignment = HorizontalAlignment.Left };
        Ui.AutomationName(morningTest, "Show the morning summary now");
        morningTest.Click += (_, _) =>
        {
            var (title, detail) = App.Summary(DateTime.Now);
            ReminderWindow.Show(new Reminder("summary|test", title, detail, null, null, DateTime.Now));
        };
        return K.Stack(
            K.Card("Reminder for new events", "Reminders pop up in the bottom right corner while PlanDeck runs in the tray, with Snooze and Done. Those that came due while it was off show when it starts (up to a day back). You can change it per event.", remind),
            K.Switch("Play a sound with reminders", null, s.ReminderSound, v => Store.Update(x => x.ReminderSound = v)),
            K.Card("Test", "How a reminder looks.", null, test),
            K.Heading("Morning summary"),
            K.Card("The day ahead", "Once a day, a card with today's events and the tasks due (overdue ones too). If the PC is off at that time, it shows when PlanDeck starts within three hours after it.", morningRow),
            K.Card("Test", "How the morning summary looks.", null, morningTest));
    }

    private UIElement CalendarSettings()
    {
        var s = Store.Current;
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
        var import = K.CardButton("Import a calendar file…", ImportCalendar);
        return K.Stack(
            K.Switch("Weeks start on Monday", null, s.MondayFirst, v => Store.Update(x => x.MondayFirst = v)),
            K.Card("Public holidays", "Shown in the calendar (national ones, worked out on this PC).", holidays),
            K.Heading("Bring your Google Calendar over"),
            K.Card("Import", "On calendar.google.com (once, while online): the gear › Settings › Import & export › Export. It downloads a .zip with your calendars; pick it here. Importing the same file again updates the events instead of doubling them. Sticky Notes and Microsoft To Do keep their notes and tasks in your Microsoft account, not on this PC, so they can't be brought over from here.", null, import));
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
                if (!Dialog.Confirm(K.Open ?? this, "Remove this phone?", $"{p.Name} won't be able to see or change your plan until it's paired again.", "Remove")) return;
                Phone.Phones.Remove(id);
                K.Refresh();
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
            new PairPhoneWindow(K.Open ?? this).ShowDialog();
            K.Refresh();
        };
        panel.Children.Add(pair);
        return panel;
    }
}
