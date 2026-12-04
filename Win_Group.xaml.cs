using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DesktopNote
{
    /// <summary>
    /// Group and stack panel. It is a single shared window like the format palette: every note
    /// opens the same instance, so opening it from another note just retargets it.
    /// </summary>
    public partial class Win_Group : RoundedWindow
    {
        public MainWindow MainWin;

        public Win_Group(MainWindow mainwin)
        {
            InitializeComponent();
            Owner = mainwin;
            MainWin = mainwin;
            App.GroupWindow = this;
            //wired in code: the xaml compiler does not resolve the event on the rounded window
            Deactivated += Window_Deactivate;
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            if (App.GroupWindow == this) App.GroupWindow = null;
        }

        public void UpdateTargets(MainWindow mainwin)
        {
            MainWin = mainwin;
            Owner = mainwin;
            Refresh();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            //the stock template keeps an 18px inner margin; a compact palette needs less
            var presenter = Template.FindName("WindowContent", this) as ContentPresenter;
            if (presenter != null) presenter.Margin = new Thickness(14, 10, 14, 12);
            Refresh();
        }

        private void Window_Deactivate(object sender, EventArgs e)
        {
            if (IsVisible) FadeOut();
        }

        /// <summary>Rebuild the group list and the state of every action button.</summary>
        internal void Refresh()
        {
            if (MainWin == null || SP_Groups == null) return;

            var current = MainWin.CurrentSetting.Group;
            SP_Groups.Children.Clear();
            foreach (var name in NoteGroups.Names)
                SP_Groups.Children.Add(BuildRow(name, NoteGroups.Members(name).Count, name == current));

            var any = NoteGroups.Names.Any();
            TB_Empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;

            var grouped = !string.IsNullOrWhiteSpace(current);
            var stacked = NoteGroups.IsStacked(current);
            Btn_Stack.Content = (string)App.Res[stacked ? "group_unstack" : "group_stack"];
            //a pile of one is just a note, so stacking only makes sense with at least two
            Btn_Stack.IsEnabled = grouped && NoteGroups.Members(current).Count > 1;
            Btn_NewNote.IsEnabled = grouped;
            Btn_Front.IsEnabled = stacked && !NoteGroups.IsFront(MainWin);
            Btn_Leave.IsEnabled = grouped;
        }

        private Button BuildRow(string name, int count, bool isCurrent)
        {
            var btn = new Button {
                Style = (Style)FindResource("GroupRowButton"),
                Margin = new Thickness(0, 1, 0, 1),
                Tag = name,
                ToolTip = string.Format((string)App.Res["group_count"], count),
            };
            if (isCurrent) btn.SetResourceReference(BackgroundProperty, "Panel.AccentSoft");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new Ellipse {
                Width = 8,
                Height = 8,
                Margin = new Thickness(3, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Fill = new SolidColorBrush(NoteGroups.ColorOf(name)),
            };
            var label = new TextBlock {
                Text = name,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var counter = new TextBlock {
                Text = count.ToString(),
                Margin = new Thickness(6, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 9,
            };
            counter.SetResourceReference(TextBlock.ForegroundProperty, "Panel.TextSoft");

            Grid.SetColumn(label, 1);
            Grid.SetColumn(counter, 2);
            grid.Children.Add(dot);
            grid.Children.Add(label);
            grid.Children.Add(counter);

            btn.Content = grid;
            btn.Click += Row_Click;
            return btn;
        }

        private void Row_Click(object sender, RoutedEventArgs e)
        {
            var name = (string)((Button)sender).Tag;
            NoteGroups.SetGroup(MainWin, name);
            Refresh();
        }

        private void Btn_NewGroup_Click(object sender, RoutedEventArgs e)
        {
            var name = (TB_NewGroup.Text ?? string.Empty).Trim();
            if (name.Length == 0) name = NoteGroups.NextName();
            TB_NewGroup.Text = string.Empty;
            NoteGroups.SetGroup(MainWin, name);
            Refresh();
        }

        private void TB_NewGroup_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Btn_NewGroup_Click(sender, null);
        }

        private void Btn_Stack_Click(object sender, RoutedEventArgs e)
        {
            var group = MainWin.CurrentSetting.Group;
            if (NoteGroups.IsStacked(group)) NoteGroups.Unstack(group);
            else NoteGroups.Stack(group, MainWin);
            Refresh();
        }

        private void Btn_NewNote_Click(object sender, RoutedEventArgs e)
        {
            var group = MainWin.CurrentSetting.Group;
            if (string.IsNullOrWhiteSpace(group)) return;
            Helpers.NewNote(null, group);
            Refresh();
        }

        private void Btn_Front_Click(object sender, RoutedEventArgs e)
        {
            NoteGroups.BringToFront(MainWin);
            Refresh();
        }

        private void Btn_Leave_Click(object sender, RoutedEventArgs e)
        {
            NoteGroups.SetGroup(MainWin, string.Empty);
            Refresh();
        }
    }
}
