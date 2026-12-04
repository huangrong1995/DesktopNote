using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using static DesktopNote.Helpers;

namespace DesktopNote
{
    /// <summary>
    /// Groups notes and collapses a group into a single pile ("stack").
    ///
    /// A stack is a cascade: every note of the group sits at the same X, each one 50px lower than
    /// the one behind it, so only the header of the back notes stays visible as a tab. The note
    /// with the highest index is the front note - it is the only one that is fully visible and
    /// keeps its real size. Back notes are shrunk to a header strip and share the front width, so
    /// the pile reads as one note with tabs instead of a ragged heap.
    ///
    /// A pile docks like a single note: when it is dropped on a screen edge it slides out of the
    /// work area until only a strip is left, and hovering that strip slides the whole pile back in.
    /// The pile owns the edge, so the individual notes never remember one themselves.
    /// </summary>
    internal static class NoteGroups
    {
        /// <summary>Distance between two notes of a stack: card inset + header height.</summary>
        internal const double TabOffset = 50d;
        /// <summary>Height of a back note: the tab plus the card inset below it.</summary>
        internal const double TabHeight = 64d;
        /// <summary>
        /// Strip a docked pile leaves at the screen edge. The card of a note is inset by 14px
        /// inside its window, so the 15px a single note uses would be almost entirely transparent
        /// and could not be hovered.
        /// </summary>
        internal const double DockPad = 30d;

        private static readonly string[] Palette = {
            "#2563EB", "#0F9D58", "#D93025", "#F9AB00",
            "#9334E6", "#00838F", "#E8710A", "#5F6368",
        };

        //re-entrancy guard: relaying out a stack resizes and moves windows, which raises events
        //that would otherwise ask for another layout
        private static bool busy;

        private static StringCollection GroupList => Properties.Settings.Default.GroupList;
        private static StringCollection StackedGroups => Properties.Settings.Default.StackedGroups;
        private static StringCollection GroupAnchors => Properties.Settings.Default.GroupAnchors;
        private static StringCollection DockedGroups => Properties.Settings.Default.DockedGroups;

        //groups whose pile is currently hidden at its edge. The edge itself lives in DockedGroups,
        //so a pile that was hovered open still knows where to go back to.
        private static readonly HashSet<string> DockedNow = new HashSet<string>();
        private static readonly Dictionary<string, DispatcherTimer> RedockTimers =
            new Dictionary<string, DispatcherTimer>();

        #region queries
        internal static IEnumerable<string> Names
            => GroupList == null ? Enumerable.Empty<string>() : GroupList.Cast<string>().Where(n => !string.IsNullOrWhiteSpace(n));

        internal static bool IsStacked(string group)
            => !string.IsNullOrWhiteSpace(group) && StackedGroups != null && StackedGroups.Cast<string>().Contains(group);

        internal static bool IsStacked(MainWindow win) => IsStacked(win.CurrentSetting.Group);

        internal static bool IsGrouped(MainWindow win) => !string.IsNullOrWhiteSpace(win.CurrentSetting.Group);

        /// <summary>Members of a group, back of the pile first, front note last.</summary>
        internal static List<MainWindow> Members(string group)
        {
            if (string.IsNullOrWhiteSpace(group)) return new List<MainWindow>();
            return App.MainWindows
                .Where(w => w.CurrentSetting.Group == group)
                .OrderBy(w => w.CurrentSetting.StackIndex)
                .ToList();
        }

        internal static bool IsFront(MainWindow win)
        {
            var members = Members(win.CurrentSetting.Group);
            return members.Count == 0 || members[members.Count - 1] == win;
        }

        /// <summary>Edge a pile is pinned to, or None when it is not pinned.</summary>
        internal static DockStatus GetDock(string group)
        {
            if (string.IsNullOrWhiteSpace(group) || DockedGroups == null) return DockStatus.None;
            foreach (var entry in DockedGroups.Cast<string>()) {
                var parts = entry.Split('|');
                if (parts.Length != 2 || parts[0] != group) continue;
                int side;
                if (int.TryParse(parts[1], out side)) return (DockStatus)side;
            }
            return DockStatus.None;
        }

        /// <summary>True while the pile is hidden at its edge right now.</summary>
        internal static bool IsDocked(string group)
            => DockedNow.Contains(group) && GetDock(group).Docked();

        internal static bool IsDocked(MainWindow win) => IsDocked(win.CurrentSetting.Group);

        internal static Color ColorOf(string group)
        {
            var i = Names.ToList().IndexOf(group);
            if (i < 0) i = 0;
            try { return (Color)ColorConverter.ConvertFromString(Palette[i % Palette.Length]); }
            catch { return Colors.SteelBlue; }
        }

        internal static string NextName()
        {
            var used = new HashSet<string>(Names);
            for (var i = 1; i < 200; i++) {
                var name = string.Format((string)App.Res["group_default_name"], i);
                if (!used.Contains(name)) return name;
            }
            return string.Format((string)App.Res["group_default_name"], used.Count + 1);
        }
        #endregion


        #region mutations
        internal static void Register(string group)
        {
            if (string.IsNullOrWhiteSpace(group) || GroupList == null) return;
            if (GroupList.Contains(group)) return;
            GroupList.Add(group);
            Setting.Save();
        }

        /// <summary>Move a note into another group (empty string removes it from its group).</summary>
        internal static void SetGroup(MainWindow win, string group)
        {
            group = (group ?? string.Empty).Trim();
            var old = win.CurrentSetting.Group;
            if (old == group) return;

            //the note has to be free before it can join a pile
            win.LeaveDock();
            win.CurrentSetting.Group = group;
            Register(group);

            Normalize(old);
            Normalize(group);
            Setting.Save();
            Layout(old, true);
            Layout(group, true);
        }

        internal static void Stack(string group, MainWindow lead = null)
        {
            if (string.IsNullOrWhiteSpace(group)) return;
            var members = Members(group);
            if (members.Count == 0) return;

            //a pile starts free: the edge is decided again from where it ends up
            StopRedock(group);
            DockedNow.Remove(group);
            SetDock(group, DockStatus.None);

            //a pile cannot be docked note by note: free every note first, otherwise the tabs would
            //be dragged to different edges
            foreach (var w in members) w.LeaveDock();

            //back to front by vertical position, and the note the action came from ends up in front
            var ordered = members.Where(w => w != lead).OrderBy(w => w.Top).ThenBy(w => w.Left).ToList();
            if (lead != null && members.Contains(lead)) ordered.Add(lead);
            for (var i = 0; i < ordered.Count; i++) ordered[i].CurrentSetting.StackIndex = i;

            var anchor = lead != null
                ? new Point(lead.Left, lead.Top)
                : new Point(ordered[0].Left, ordered[0].Top);
            SetAnchor(group, anchor);
            if (StackedGroups != null && !StackedGroups.Contains(group)) StackedGroups.Add(group);
            Setting.Save();
            Layout(group, true);
            //a pile sitting on an edge hides there right away, exactly like a single note
            SnapToEdge(group);
        }

        internal static void Unstack(string group)
        {
            if (!IsStacked(group)) return;
            var members = Members(group);
            var anchor = GetAnchor(group);

            StopRedock(group);
            DockedNow.Remove(group);
            SetDock(group, DockStatus.None);
            StackedGroups.Remove(group);
            RemoveAnchor(group);
            Setting.Save();

            //spread the pile into a cascade around where it was, so nothing lands off screen
            for (var i = 0; i < members.Count; i++) {
                var pos = new Point(anchor.X + i * 24d, anchor.Y + i * 24d);
                members[i].LeaveDock();
                members[i].CurrentSetting.Win_Pos = pos;
                members[i].RestoreFreeShape();
                members[i].MoveTo(pos.X, pos.Y, true);
            }
        }

        internal static void StackAll()
        {
            foreach (var name in Names.ToList())
                if (Members(name).Count > 1) Stack(name);
        }

        internal static void UnstackAll()
        {
            if (StackedGroups == null) return;
            foreach (var name in StackedGroups.Cast<string>().ToList()) Unstack(name);
        }

        /// <summary>Put a note on top of its pile.</summary>
        internal static void BringToFront(MainWindow win)
        {
            if (busy || !IsStacked(win)) return;
            var members = Members(win.CurrentSetting.Group);
            if (members.Count < 2 || members[members.Count - 1] == win) return;

            busy = true;
            try {
                members.Remove(win);
                members.Add(win);
                for (var i = 0; i < members.Count; i++) members[i].CurrentSetting.StackIndex = i;
                LayoutCore(win.CurrentSetting.Group, true);
                win.Activate();
            }
            finally { busy = false; }
        }

        /// <summary>Drag the whole pile by a delta. Called on every mouse move while dragging.</summary>
        internal static void MoveStack(string group, double dx, double dy)
        {
            var anchor = GetAnchor(group);
            SetAnchor(group, new Point(anchor.X + dx, anchor.Y + dy));
            foreach (var w in Members(group)) w.MoveTo(w.Left + dx, w.Top + dy, false);
        }

        /// <summary>Stop any running move animation of a pile, so a drag starts from where it is.</summary>
        internal static void CancelMoves(string group)
        {
            foreach (var w in Members(group)) w.CancelMoveAnimations();
        }

        internal static void OnNoteClosed(MainWindow win)
        {
            var group = win.CurrentSetting.Group;
            if (string.IsNullOrWhiteSpace(group) || App.Quitting) return;

            if (Members(group).Count == 0) {
                StopRedock(group);
                DockedNow.Remove(group);
                GroupList?.Remove(group);
                StackedGroups?.Remove(group);
                SetDock(group, DockStatus.None);
                RemoveAnchor(group);
                Setting.Save();
                return;
            }
            Normalize(group);
            Setting.Save();
            Layout(group, true);
        }

        /// <summary>
        /// Restore stacks after startup, and drop groups whose notes are no longer open.
        /// </summary>
        internal static void ApplyAll()
        {
            foreach (var name in Names.ToList()) {
                var members = Members(name);
                if (members.Count == 0) {
                    StopRedock(name);
                    DockedNow.Remove(name);
                    GroupList.Remove(name);
                    StackedGroups?.Remove(name);
                    SetDock(name, DockStatus.None);
                    RemoveAnchor(name);
                    continue;
                }
                Normalize(name);
            }
            //notes can carry a group that is missing from the list, e.g. after a settings reset
            foreach (var win in App.MainWindows)
                if (IsGrouped(win)) Register(win.CurrentSetting.Group);

            foreach (var name in Names.ToList()) {
                if (!IsStacked(name)) continue;
                //a pile that was hidden at an edge comes back hidden
                if (GetDock(name).Docked() && AutoDockEnabled(Members(name))) DockedNow.Add(name);
                Layout(name, false);
            }

            Setting.Save();
        }
        #endregion


        #region layout
        private static void Normalize(string group)
        {
            if (string.IsNullOrWhiteSpace(group)) return;
            Register(group);
            var members = Members(group);
            for (var i = 0; i < members.Count; i++) members[i].CurrentSetting.StackIndex = i;
        }

        internal static void Layout(string group, bool animate)
        {
            if (busy || !IsStacked(group)) return;
            busy = true;
            try { LayoutCore(group, animate); }
            finally { busy = false; }
        }

        private static void LayoutCore(string group, bool animate)
        {
            if (!IsStacked(group)) return;
            var members = Members(group);
            if (members.Count == 0) return;

            var anchor = ClampAnchor(GetAnchor(group), members);
            SetAnchor(group, anchor);

            //the free anchor is kept, so a pile that was hovered open slides back to the same place
            var side = IsDocked(group) ? GetDock(group) : DockStatus.None;
            var target = anchor;
            if (side.Docked()) {
                Rect work;
                try { work = new GetCurrentMonitor().GetInfo(members[0]); }
                catch { work = Rect.Empty; }
                if (work.IsEmpty || work.Width <= 0 || work.Height <= 0) side = DockStatus.None;
                else target = DockedAnchor(anchor, side, members, work);
            }

            PlaceMembers(members, target, animate);
            ApplyShape(members);
            ApplyZOrder(members);
            foreach (var w in members) w.SetPileDockState(side, animate);
        }

        private static void PlaceMembers(List<MainWindow> members, Point anchor, bool animate)
        {
            for (var i = 0; i < members.Count; i++)
                members[i].MoveTo(anchor.X, anchor.Y + i * TabOffset, animate);
        }

        /// <summary>Keep the whole cascade of tabs reachable inside the monitor of the pile.</summary>
        private static Point ClampAnchor(Point anchor, List<MainWindow> members)
        {
            Rect work;
            try { work = new GetCurrentMonitor().GetInfo(members[0]); }
            catch { return anchor; }
            if (work.IsEmpty || work.Width <= 0 || work.Height <= 0) return anchor;

            var tabs = (members.Count - 1) * TabOffset;
            var maxX = Math.Max(work.Left, work.Right - 160d);
            var maxY = Math.Max(work.Top, work.Bottom - 140d - tabs);
            return new Point(
                Math.Max(work.Left, Math.Min(anchor.X, maxX)),
                Math.Max(work.Top, Math.Min(anchor.Y, maxY)));
        }

        /// <summary>
        /// Back notes become header strips as wide as the front note; the front note gets its real
        /// size back.
        /// </summary>
        private static void ApplyShape(List<MainWindow> members)
        {
            var front = members[members.Count - 1];
            var width = front.ActualWidth > 0 ? front.ActualWidth : front.Width;
            for (var i = 0; i < members.Count; i++) {
                var w = members[i];
                if (w == front) w.RestoreFreeShape();
                else w.SetTabShape(width);
            }
        }

        /// <summary>Re-apply the tab widths, e.g. after the front note was resized.</summary>
        internal static void SyncShape(string group)
        {
            if (busy || !IsStacked(group)) return;
            var members = Members(group);
            if (members.Count < 2) return;
            busy = true;
            try { ApplyShape(members); }
            finally { busy = false; }
        }

        private static void ApplyZOrder(List<MainWindow> members)
        {
            //topmost windows are ordered by activation, so raise them back to front in order
            foreach (var w in members) WinAPI.BringToTop(w);
        }
        #endregion


        #region docking the whole pile
        private static void SetDock(string group, DockStatus side)
        {
            if (DockedGroups == null || string.IsNullOrWhiteSpace(group)) return;
            for (var i = DockedGroups.Count - 1; i >= 0; i--)
                if (DockedGroups[i].Split('|')[0] == group) DockedGroups.RemoveAt(i);
            if (side.Docked()) DockedGroups.Add(group + "|" + (int)side);
        }

        private static double FrontWidth(List<MainWindow> members)
        {
            var front = members[members.Count - 1];
            return front.ActualWidth > 0 ? front.ActualWidth : front.Width;
        }

        private static double PileHeight(List<MainWindow> members)
        {
            var front = members[members.Count - 1];
            var h = front.ActualHeight > 0 ? front.ActualHeight : front.Height;
            return (members.Count - 1) * TabOffset + h;
        }

        private static Rect WorkAreaOf(List<MainWindow> members)
        {
            try { return new GetCurrentMonitor().GetInfo(members[0]); }
            catch { return Rect.Empty; }
        }

        /// <summary>Edge the pile is touching right now, or None when it sits free on the desktop.</summary>
        private static DockStatus DetectSide(string group, List<MainWindow> members)
        {
            var work = WorkAreaOf(members);
            if (work.IsEmpty || work.Width <= 0 || work.Height <= 0) return DockStatus.None;

            var anchor = GetAnchor(group);
            var w = FrontWidth(members);
            var h = PileHeight(members);
            //a pile bigger than the work area is always "touching" that axis, which says nothing
            //about where the user dropped it, so those edges are not considered
            if (w <= work.Width) {
                if (anchor.X <= work.Left) return DockStatus.Left;
                if (anchor.X + w >= work.Right) return DockStatus.Right;
            }
            if (h <= work.Height) {
                if (anchor.Y <= work.Top) return DockStatus.Top;
                if (anchor.Y + h >= work.Bottom) return DockStatus.Bottom;
            }
            return DockStatus.None;
        }

        /// <summary>Where the pile sits while it is hidden: only DockPad pixels stay on screen.</summary>
        private static Point DockedAnchor(Point free, DockStatus side, List<MainWindow> members, Rect work)
        {
            var w = FrontWidth(members);
            var h = PileHeight(members);
            switch (side) {
                case DockStatus.Left: return new Point(work.Left - w + DockPad, free.Y);
                case DockStatus.Right: return new Point(work.Right - DockPad, free.Y);
                case DockStatus.Top: return new Point(free.X, work.Top - h + DockPad);
                case DockStatus.Bottom: return new Point(free.X, work.Bottom - DockPad);
                default: return free;
            }
        }

        /// <summary>
        /// A pile hides as a whole, so one member with auto dock on is enough - the notes of a
        /// group can easily disagree, and asking only the front one made the pile look broken.
        /// </summary>
        private static bool AutoDockEnabled(List<MainWindow> members)
        {
            foreach (var w in members)
                if (w.CurrentSetting.AutoDock) return true;
            return false;
        }

        /// <summary>Hide the pile at the edge it is pinned to.</summary>
        internal static void DockStack(string group, bool animate = true)
        {
            if (!IsStacked(group) || !GetDock(group).Docked()) return;
            var members = Members(group);
            if (members.Count == 0) return;

            if (!AutoDockEnabled(members)) {
                //auto dock was switched off: leave the pile where it is, free
                DockedNow.Remove(group);
                SetDock(group, DockStatus.None);
                Layout(group, animate);
                return;
            }
            DockedNow.Add(group);
            Layout(group, animate);
        }

        /// <summary>Slide the pile back into the work area. It goes back to its edge when left alone.</summary>
        internal static void UnDockStack(string group, bool animate = true, bool scheduleRedock = true)
        {
            if (!IsStacked(group) || !IsDocked(group)) return;
            DockedNow.Remove(group);
            Layout(group, animate);
            if (scheduleRedock) ScheduleRedock(group);
            else Setting.Save();
        }

        /// <summary>
        /// Take the pile off its edge where it currently is, so a drag continues from there instead
        /// of jumping to the free position.
        /// </summary>
        internal static void ReleaseFromDock(string group)
        {
            if (!IsStacked(group) || !IsDocked(group)) return;
            var members = Members(group);
            if (members.Count == 0) return;

            StopRedock(group);
            DockedNow.Remove(group);
            SetAnchor(group, new Point(members[0].Left, members[0].Top));
            //no layout here: clamping the anchor would pull the pile back into the work area and
            //the drag would start from the wrong place
            foreach (var w in members) w.SetPileDockState(DockStatus.None, false);
            Setting.Save();
        }

        /// <summary>
        /// Decide the edge of a pile from where it was dropped: touching an edge hides it there,
        /// anywhere else leaves it free.
        /// </summary>
        internal static void SnapToEdge(string group)
        {
            if (!IsStacked(group)) return;
            var members = Members(group);
            if (members.Count == 0) return;

            var auto = AutoDockEnabled(members);
            var side = auto ? DetectSide(group, members) : DockStatus.None;
            SetDock(group, side);
            if (side.Docked()) DockedNow.Add(group);
            else DockedNow.Remove(group);
            Layout(group, true);
            Setting.Save();
        }

        /// <summary>Show a hidden pile for a moment, then hide it again (second launch of the app).</summary>
        internal static void PeekStack(string group)
        {
            if (!IsStacked(group) || !IsDocked(group)) return;
            UnDockStack(group, true, false);
            StopRedock(group);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            timer.Tick += (s, e) => {
                timer.Stop();
                RedockTimers.Remove(group);
                if (!IsStacked(group) || !GetDock(group).Docked()) return;
                if (ShouldDock(group)) DockStack(group);
                else ScheduleRedock(group);
            };
            RedockTimers[group] = timer;
            timer.Start();
        }

        private static void ScheduleRedock(string group)
        {
            if (!IsStacked(group) || !GetDock(group).Docked()) return;
            if (RedockTimers.TryGetValue(group, out var running) && running.IsEnabled) return;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (s, e) => {
                timer.Stop();
                RedockTimers.Remove(group);
                if (!IsStacked(group) || !GetDock(group).Docked()) return;
                if (ShouldDock(group)) DockStack(group);
                else ScheduleRedock(group); //still in use: look again later
            };
            RedockTimers[group] = timer;
            timer.Start();
        }

        private static void StopRedock(string group)
        {
            if (!RedockTimers.TryGetValue(group, out var timer)) return;
            timer.Stop();
            RedockTimers.Remove(group);
        }

        /// <summary>True when no note of the pile is being used, so the pile may hide again.</summary>
        private static bool ShouldDock(string group)
        {
            var members = Members(group);
            if (members.Count == 0) return false;
            foreach (var w in members)
                if (!w.CanAutoDock()) return false;
            return true;
        }
        #endregion


        #region anchors
        private static Point GetAnchor(string group)
        {
            if (GroupAnchors != null) {
                foreach (var entry in GroupAnchors.Cast<string>()) {
                    var parts = entry.Split('|');
                    if (parts.Length != 3 || parts[0] != group) continue;
                    double x, y;
                    if (double.TryParse(parts[1], out x) && double.TryParse(parts[2], out y)) return new Point(x, y);
                }
            }
            //no anchor yet: fall back to the back-most note of the pile
            var members = Members(group);
            if (members.Count == 0) return new Point(0, 0);
            return new Point(members[0].Left, members[0].Top);
        }

        private static void SetAnchor(string group, Point anchor)
        {
            if (GroupAnchors == null) return;
            var entry = group + "|" + anchor.X.ToString("R") + "|" + anchor.Y.ToString("R");
            for (var i = 0; i < GroupAnchors.Count; i++) {
                if (GroupAnchors[i].Split('|')[0] != group) continue;
                GroupAnchors[i] = entry;
                return;
            }
            GroupAnchors.Add(entry);
        }

        private static void RemoveAnchor(string group)
        {
            if (GroupAnchors == null) return;
            for (var i = GroupAnchors.Count - 1; i >= 0; i--)
                if (GroupAnchors[i].Split('|')[0] == group) GroupAnchors.RemoveAt(i);
        }
        #endregion
    }
}
