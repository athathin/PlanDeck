# Changelog

What changed in each version of PlanDeck. The newest version is always on the
[releases page](https://github.com/athathin/PlanDeck/releases/latest), and PlanDeck installs it by itself (Settings › System).

## 0.3.8 (27 Dec 2026)

New:
- `PlanDeck.exe --add task|event|note <words>` adds something without opening a window ("--add event dentist tomorrow 15:00"), for shortcuts
  and other programs.

Fixed:
- A settings or data file that another program holds open for a moment no longer makes PlanDeck start empty, and a damaged one is kept as a copy.
- The phone could show a change up to 25 seconds late.

## 0.3.6 (24 Dec 2026)

Security:
- Updates are only installed when they carry the developer's signature. A file that somebody else puts on PlanDeck's GitHub page is never
  installed; Settings › System then says so.

## 0.3.5 (23 Dec 2026)

New:
- Settings › System › Shortcuts: switches that put PlanDeck on the desktop and in the Start menu, or take it away again.

## 0.3.4 (22 Dec 2026)

Fixed:
- A repeating task put off to a later day (an every-Monday task moved to Wednesday) skipped a week when it was done: it now comes back on
  the next Monday.

## 0.3.3 (22 Dec 2026)

Fixed:
- An update whose download stalls no longer keeps PlanDeck from opening: after 30 seconds without any data it gives up, PlanDeck starts
  as it is, and the update is tried again later.

## 0.3.2 (19 Dec 2026)

Fixed:
- The Settings window is now a normal window: it has its own taskbar button, other windows can go in front of it,
  and minimizing it sends it to the taskbar instead of a small bar at the bottom of the screen. It still opens
  over PlanDeck's window and closes with it.

## 0.3.1 (19 Dec 2026)

New:
- Custom reminders: "Custom…" in an event's reminder list sets one of your own, so many minutes, hours, days or weeks before
  (an all-day event: so many days before, at a time of your choice). They sync with PlanDeck on the phone.

Changed:
- The theme changes at once: picking Dark, Light or Follow Windows in Settings › Appearance repaints every open window,
  the sticky notes, the reminders, the title bars and the tray menu straight away, with no restart. Follow Windows also
  follows Windows while PlanDeck runs.

Bug fixes:
- In the light theme the ring around the chosen color (in an event and in a note) was white on a light background and
  couldn't be seen.

## 0.3.0 (13 Dec 2026)

New:
- A light theme. Settings › Appearance picks Dark, Light or Follow Windows; the new look comes with the next start
  (Restart now does it at once). The title bar and the tray menu follow it too.
- Settings are a window of their own, laid out like GameDeck's: sections on the left (General, Reminders, Calendar and Phone),
  then Appearance, System and Support, the same in every Deck app.
- Uninstall in Settings › System. With AppDeck installed it does it (and keeps its list right); without it, PlanDeck removes
  itself: its shortcuts and start-up entry go, and its folder (and, if you tick it, its data) go to the Recycle Bin.
- Settings › Support: Donate with PayPal, the GitHub page, and Report a problem.
- Notes and all-day events get pale colors in the light theme.

## 0.2.1 (13 Dec 2026)

Bug fixes:
- Updates and release notes work even when GitHub's limit is reached. GitHub answers the Deck apps' questions only 60
  times an hour per PC, for all of them together; after that PlanDeck said "GitHub couldn't be reached" and the release notes
  couldn't be read. It now reads the newest version from GitHub's release page and the notes from the changelog, which
  have no such limit.
- No more build warnings from the tray menu code.

## 0.2.0 (13 Dec 2026)

New:
- **Pictures in notes**: paste a screenshot or a copied picture with Ctrl+V, drop picture files on a note, or use the
  picture button. They show under the text; click one to open it, right-click to copy or remove it.
- **Your own note order**: drag a card onto another to put it there.
- **Pinned notes stay at the top** of the Notes page, under their own "Pinned" heading.
- **Custom colors**: besides the nine colors, pick any color of your own for a note (Custom color… in the note, its
  menu or the sticky's menu).
- **A title above a line**: the note editor shows the first line as the note's title, with a line under it. Enter in the
  title goes on to the text.
- Clicking the empty space next to the notes closes the open note, and the cards move back into their places.

Fixes:
- Checklist boxes in notes are now as big as the text next to them, and lines with a box are no taller than the
  others, so the cursor no longer changes size or jumps between lines.
- The mouse pointer turns into a hand over a checklist box (a click ticks it).
- The tray menu's highlight now has the same gap on both sides.

## 0.1.1 (13 Dec 2026)

Bug fixes:
- The release notes window shows its ✕ (close) button properly again: it was cut down to a "›".

## 0.1.0 (13 Dec 2026)

The first release on GitHub. Version numbers start again from 0.1.0 here.

New:
- **Updates**: PlanDeck installs new versions from GitHub by itself, when it starts and once a day while it waits in
  the tray (Settings › Updates, on by default). Check now, any time, from the same card.
- **Release notes** after each update: what changed, as updates and bug fixes, with a link to report a bug, request a
  feature, or share a thought. Settings › Updates shows them again, or turns them off.
