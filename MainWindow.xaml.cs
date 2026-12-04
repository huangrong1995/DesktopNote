using Hardcodet.Wpf.TaskbarNotification;
using DesktopNote.Markdown;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static DesktopNote.Helpers;

namespace DesktopNote
{
    public class ThicknessConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            Thickness p;
            if (parameter == null) p = new Thickness(1);
            else p = (Thickness)new System.Windows.ThicknessConverter().ConvertFrom(parameter);
            var d = (double)value;
            return new Thickness(d * p.Left, d * p.Top, d * p.Right, d * p.Bottom);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }


    public partial class MainWindow : Window
    {
        internal readonly Setting CurrentSetting;
        internal readonly object lock_save = new object();

        //override CurrentSetting with values loaded from note content file
        private const int SaveCountDownValue = 2000;
        private int SaveCountDown = 0;
        private readonly CancellationTokenSource SaveCountDownCancel = new CancellationTokenSource();
        private Task SaveNoteTask;
        //drag state for moving the note by its paper/header. Only valid between mouse down and up,
        //so a click inside the text can never be mistaken for a drag.
        private bool DragArmed;
        private bool DragStarted;
        private Point DragOrigin;
        //true while the note is shrunk to a header strip inside a stack
        private bool TabShaped;
        private DispatcherTimer DockTimer;
        private DispatcherTimer UndockTimer;
        private bool IsResizing;
        //work area of the monitor this note is currently on. Refreshed before every dock/undock,
        //so notes on different monitors don't share one global rect.
        private Rect DockScreenRect;

        //markdown state
        private NoteView view = NoteView.Rich;
        private double mdBaseSize = 13;


        public MainWindow(Setting setting)
        {
            InitializeComponent();
            CurrentSetting = setting;
            CurrentSetting.MainWin = this;
        }

        //public MainWindow(string path)
        //{
        //    InitializeComponent();
        //    note_path = path;
        //}


        #region Docking
        private DockStatus LastDockedTo;

        public DockStatus DockedTo
        {
            get { return (DockStatus)GetValue(DockedToProperty); }
            set { SetValue(DockedToProperty, value); }
        }
        public static readonly DependencyProperty DockedToProperty =
            DependencyProperty.Register("DockedTo", typeof(DockStatus), typeof(MainWindow), new PropertyMetadata(DockStatus.None, new PropertyChangedCallback(OnDockedToChanged)));


        private static void OnDockedToChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var ds = (DockStatus)e.NewValue;
            var win = (MainWindow)d;
            if (ds == DockStatus.None) {
                win.ResizeMode = ResizeMode.CanResizeWithGrip;
                //a tab of a pile keeps its grip hidden, it has no body to resize
                if (win.Grip_Resize != null && !win.TabShaped) win.Grip_Resize.Visibility = Visibility.Visible;
            }
            else {
                win.ResizeMode = ResizeMode.NoResize;
                //a docked note is a 15px strip: there is nothing to grab there
                if (win.Grip_Resize != null) win.Grip_Resize.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>
        /// Dock the MainWindow based on its location.
        /// </summary>
        /// <param name="changePos">Update LastDockStatus if set to True.</param>
        internal void DockToSide(bool changePos = false)
        {
            if (DockedTo != DockStatus.None) return;
            //a stack is a pile of tabs: it has no single edge to snap to
            if (IsStacked) return;
            DockScreenRect = new GetCurrentMonitor().GetInfo(this);

            double toval;
            DependencyProperty tgtpro;
            double pad = 15d;
            DockStatus dockto;
            if (changePos) {
                if (Left <= DockScreenRect.Left) //dock left
                {
                    toval = DockScreenRect.Left - ActualWidth + pad;
                    tgtpro = LeftProperty;
                    dockto = DockStatus.Left;
                }

                else if (Left + ActualWidth >= DockScreenRect.Right) //dock right
                {
                    toval = DockScreenRect.Right - pad;
                    tgtpro = LeftProperty;
                    dockto = DockStatus.Right;
                }

                else if (Top <= DockScreenRect.Top) //dock top
                {
                    toval = DockScreenRect.Top - ActualHeight + pad;
                    tgtpro = TopProperty;
                    dockto = DockStatus.Top;
                }

                else if (Top + ActualHeight >= DockScreenRect.Bottom) //dock bottom
                {
                    toval = DockScreenRect.Bottom - pad;
                    tgtpro = TopProperty;
                    dockto = DockStatus.Bottom;
                }
                else {
                    LastDockedTo = DockStatus.None;
                    return;
                }
                LastDockedTo = dockto;
            }
            else //restore last docking position
            {
                dockto = LastDockedTo;
                switch (LastDockedTo) {
                    case DockStatus.Left:
                        toval = DockScreenRect.Left - ActualWidth + pad;
                        tgtpro = LeftProperty;
                        break;
                    case DockStatus.Right:
                        toval = DockScreenRect.Right - pad;
                        tgtpro = LeftProperty;
                        break;
                    case DockStatus.Top:
                        toval = DockScreenRect.Top - ActualHeight + pad;
                        tgtpro = TopProperty;
                        break;
                    case DockStatus.Bottom:
                        toval = DockScreenRect.Bottom - pad;
                        tgtpro = TopProperty;
                        break;
                    default:
                        return;
                }
            }

            var anim_move = new DoubleAnimation(toval, new Duration(new TimeSpan(0, 0, 0, 0, 500))) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            //when the animation ends, write the target value to the local property and clear the animation,
            //so the animated value doesn't keep overriding Left/Top and block dragging afterwards.
            var move_target_prop = tgtpro;
            anim_move.Completed += (s, e) => {
                BeginAnimation(move_target_prop, null);
                SetValue(move_target_prop, toval);
            };
            var anim_fade = new DoubleAnimation(0.4, new Duration(new TimeSpan(0, 0, 0, 0, 300))) {
                BeginTime = new TimeSpan(0, 0, 0, 0, 200)
            };
            var anim_prop = new ObjectAnimationUsingKeyFrames();
            anim_prop.KeyFrames.Add(new DiscreteObjectKeyFrame(DockStatus.Docking, KeyTime.FromTimeSpan(new TimeSpan(0, 0, 0))));
            anim_prop.KeyFrames.Add(new DiscreteObjectKeyFrame(dockto, KeyTime.FromTimeSpan(new TimeSpan(0, 0, 0, 0, 500))));
            BeginAnimation(tgtpro, anim_move);
            BeginAnimation(OpacityProperty, anim_fade);
            BeginAnimation(DockedToProperty, anim_prop);
        }

        internal void UnDock()
        {
            //a pile is hidden and shown as a whole
            if (IsStacked) {
                NoteGroups.UnDockStack(CurrentSetting.Group);
                return;
            }
            if (!DockedTo.Docked()) return; //not docked
            DockScreenRect = new GetCurrentMonitor().GetInfo(this);

            double toval;
            DependencyProperty tgtpro;
            //double pad = 15d;
            DockStatus dockto;
            if (DockedTo == DockStatus.Left) //Me.Left = DockScreenRect.left - Me.ActualWidth + pad Then
            {
                toval = DockScreenRect.Left;
                tgtpro = LeftProperty;
                dockto = DockStatus.None;
            }
            else if (DockedTo == DockStatus.Right) //Me.Left = DockScreenRect.right - pad Then
            {
                toval = DockScreenRect.Right - ActualWidth;
                tgtpro = LeftProperty;
                dockto = DockStatus.None;
            }
            else if (DockedTo == DockStatus.Top) //Me.Top = DockScreenRect.top - Me.ActualHeight + pad Then
            {
                toval = DockScreenRect.Top;
                tgtpro = TopProperty;
                dockto = DockStatus.None;
            }
            else if (DockedTo == DockStatus.Bottom) //Me.Top = DockScreenRect.bottom - pad Then
            {
                toval = DockScreenRect.Bottom - ActualHeight;
                tgtpro = TopProperty;
                dockto = DockStatus.None;
            }
            else
                return;

            var anim_move = new DoubleAnimation(toval, new Duration(new TimeSpan(0, 0, 0, 0, 300)), FillBehavior.Stop) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var anim_fade = new DoubleAnimationUsingKeyFrames();
            anim_fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(new TimeSpan(0, 0, 0))));
            var anim_prop = new ObjectAnimationUsingKeyFrames();
            anim_prop.KeyFrames.Add(new DiscreteObjectKeyFrame(DockStatus.Docking, KeyTime.FromTimeSpan(new TimeSpan(0, 0, 0))));
            anim_prop.KeyFrames.Add(new DiscreteObjectKeyFrame(dockto, KeyTime.FromTimeSpan(new TimeSpan(0, 0, 0, 0, 500))));

            BeginAnimation(tgtpro, anim_move);
            BeginAnimation(OpacityProperty, anim_fade);
            BeginAnimation(DockedToProperty, anim_prop);


            if (!CurrentSetting.AutoDock) return;
            //create timer if not already created, to dock when conditions met
            if (DockTimer != null && DockTimer.IsEnabled) return;
            DockTimer = new DispatcherTimer() { Interval = TimeSpan.FromSeconds(2) };
            Debug.Print("DockTimer created.");

            DockTimer.Tick += (s1, e1) => {
                //!LastDockedTo.Docked() = not attached to any side
                if (!CurrentSetting.AutoDock || DockedTo.Docked() || !LastDockedTo.Docked()) {
                    DockTimer.Stop();
                    DockTimer = null;
                    Debug.Print("DockTimer stopped.");
                }
                else if (ShouldDock()) {
                    DockToSide();
                    DockTimer.Stop();
                    DockTimer = null;
                    Debug.Print("DockTimer stopped.");
                }
            };
            DockTimer.Start();
            Debug.Print("DockTimer started.");
        }

        /// <summary>
        /// Check whether MainWindow should dock based on various mouse, keyboard and window conditions.
        /// Should be used with DockToSide(false) as when changePos is true, additional conditions will cause LastDockStatus update to be ignored.
        /// </summary>
        private bool ShouldDock()
        {
#if DEBUG
            Debug.Print(
                $@"Snapped: {LastDockedTo != DockStatus.None}; " +
                $@"NoInteraction: {!RTB_Main.IsKeyboardFocusWithin && !Win_Main.IsMouseOver && !Win_Main.IsStylusOver}; " +
                $@"NotResizing: {!IsResizing}; " +
                $@"NoChildWin: {
                    (App.FormatWindow == null || !App.FormatWindow.MainWin.Equals(this) || App.FormatWindow.Opacity == 0) &&
                    (App.SearchWindow == null || !App.SearchWindow.MainWin.Equals(this) || App.SearchWindow.Opacity == 0) &&
                    (App.OptionsWindow == null || !App.OptionsWindow.MainWin.Equals(this) || App.OptionsWindow.Opacity == 0)
                }"
            );
#endif
            if (CurrentSetting.AutoDock &&
                LastDockedTo != DockStatus.None &&
                !IsStacked &&
                !RTB_Main.IsKeyboardFocusWithin && !Win_Main.IsMouseOver && !Win_Main.IsStylusOver &&
                !IsResizing &&
                (App.FormatWindow == null || !App.FormatWindow.MainWin.Equals(this) || App.FormatWindow.Opacity == 0) &&
                (App.SearchWindow == null || !App.SearchWindow.MainWin.Equals(this) || App.SearchWindow.Opacity == 0) &&
                (App.OptionsWindow == null || !App.OptionsWindow.MainWin.Equals(this) || App.OptionsWindow.Opacity == 0))
                return true;
            return false;
        }

        private void Win_Main_MouseEnter(object sender, MouseEventArgs e)
        {
            //hovering the strip of a hidden pile slides the whole pile back in. The pile decides,
            //not the note that happens to be under the cursor: their settings can differ.
            if (IsStacked) {
                if (NoteGroups.IsDocked(CurrentSetting.Group)) NoteGroups.UnDockStack(CurrentSetting.Group);
                return;
            }
            if (!CurrentSetting.AutoDock || !DockedTo.Docked()) return;

            if (CurrentSetting.UndockDelay > 0) {
                if (UndockTimer != null && UndockTimer.IsEnabled) return;
                UndockTimer = new DispatcherTimer() { Interval = TimeSpan.FromMilliseconds(CurrentSetting.UndockDelay) };
                UndockTimer.Tick += (s1, e1) => {
                    Debug.Print("UndockTimer tick.");
                    UndockTimer.Stop();
                    UndockTimer = null;
                    if (IsMouseOver || IsStylusOver) UnDock();
                };
                UndockTimer.Start();
            }
            else {
                UnDock();
            }
        }

        private void Rec_BG_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var moved = DragStarted;
            EndDrag();
            if (IsStacked) {
                //a plain click on a tab brings that note to the front of the pile; a real drag
                //decides whether the pile hides at the edge it was dropped on
                if (moved) NoteGroups.SnapToEdge(CurrentSetting.Group);
                else NoteGroups.BringToFront(this);
                return;
            }
            //only snap to the screen edge after the note was actually dragged, not on a plain click
            if (moved && CurrentSetting.AutoDock) DockToSide(true);
        }

        //private void Win_Main_MouseLeave(object sender, MouseEventArgs e)
        //{
        //    if (ShouldDock()) DockToSide();
        //}

        //private void RTB_Main_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        //{
        //    if (ShouldDock()) DockToSide();
        //}
        #endregion

        #region RichTextBox Events
        private void RTB_Main_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdatePlaceholder();
            if (RTB_Main.IsFocused) {
                SaveCountDown = SaveCountDownValue;
                HideStatus();
            }
        }

        private void RTB_Main_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
                App.FormatWindow.ToggleStrike(null, null);
            else if (e.Key == Key.V && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
                App.FormatWindow.PasteAsText(null, null);
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                App.FormatWindow.Find(null, null);
            else if (e.Key == Key.H && Keyboard.Modifiers == ModifierKeys.Control)
                App.FormatWindow.ToggleHighlight(null, null);
        }

        private void RTB_Main_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            //when padding is set on list, changing font size results in incorrect bullet position.
            if (Keyboard.Modifiers == ModifierKeys.Control) {
                e.Handled = true;
                if (e.Delta > 0) //wheel up
                    App.FormatWindow.IncreaseSize(null, null);
                else
                    App.FormatWindow.DecreaseSize(null, null);
            }
        }

        private void RTB_Main_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            App.FormatWindow.UpdateTargets(this);
        }

        private void RTB_Main_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            e.Handled = true;
            //update caller
            App.FormatWindow.UpdateTargets(this);
            App.FormatWindow.FadeIn();
            if (App.FormatWindow.Opacity == 1)//refresh values manually when the window is already visible.
                App.FormatWindow.LoadValues();
        }

        /// <summary>
        /// The floating palette is a separate top-level window, so a click inside the note is
        /// the only reliable "click away" signal. This must live on the whole window: the note
        /// has three interchangeable content hosts (rich text, markdown source and markdown
        /// preview) and the old handler was only attached to the rich-text one, which left the
        /// palette impossible to dismiss in markdown mode.
        /// </summary>
        private void Win_Main_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            var palette = App.FormatWindow;
            if (palette != null && palette.IsVisible && !IsWithin(e.OriginalSource, Btn_More)) palette.FadeOut();

            var groups = App.GroupWindow;
            if (groups != null && groups.IsVisible && !IsWithin(e.OriginalSource, Btn_Group)) groups.FadeOut();
        }

        private static bool IsWithin(object originalSource, DependencyObject ancestor)
        {
            var node = originalSource as DependencyObject;
            while (node != null) {
                if (ReferenceEquals(node, ancestor)) return true;
                node = node is Visual || node is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
            return false;
        }

        private void RTB_Main_PreviewDrag(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.Copy;
            UnDock();

            e.Handled = true;
        }

        private void RTB_Main_PreviewDrop(object sender, DragEventArgs e)
        {
            var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (paths == null || paths.Length == 0) return;

            foreach (var path in paths) {
                BitmapSource bs;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read)) {
                    bs = GetImageSource(fs);
                }
                if (bs == null) continue;

                var ele = RTB_Main.CaretPosition.GetAdjacentElement(LogicalDirection.Forward);
                GetParent<Paragraph>(ele, true)?.Inlines.Add(new Image() {
                    Source = bs,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Left,
                });
            }
        }
        #endregion

        #region Rect Events
        private void Rec_BG_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;

            if (e.ClickCount == 2) {
                if (WindowState == WindowState.Normal)
                    WindowState = WindowState.Maximized;
                else if (WindowState == WindowState.Maximized)
                    WindowState = WindowState.Normal;
                return;
            }

            //a click that lands in the text, the rendered preview or a button belongs to that control.
            //arming the drag here would steal text selection and make the note jump on a plain click.
            if (IsInteractiveSource(e.OriginalSource)) return;

            DragArmed = true;
            DragStarted = false;
            DragOrigin = e.GetPosition(this);
            Rec_BG.CaptureMouse();
        }

        private void Rec_BG_MouseMove(object sender, MouseEventArgs e)
        {
            if (!DragArmed || e.LeftButton != MouseButtonState.Pressed) return;

            var pos = e.GetPosition(this);
            var dx = pos.X - DragOrigin.X;
            var dy = pos.Y - DragOrigin.Y;

            //a click always jitters by a pixel or two, so require a real drag distance first
            if (!DragStarted) {
                if (Math.Abs(dx) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(dy) < SystemParameters.MinimumVerticalDragDistance) return;
                DragStarted = true;
                //a pile moves as one: take it off its edge first, then stop every member's own
                //animation so the drag starts from where the pile really is
                if (IsStacked) {
                    NoteGroups.ReleaseFromDock(CurrentSetting.Group);
                    NoteGroups.CancelMoves(CurrentSetting.Group);
                }
            }

            if (IsStacked) {
                NoteGroups.MoveStack(CurrentSetting.Group, dx, dy);
                return;
            }

            Left += dx;
            Top += dy;
        }

        private void Rec_BG_LostMouseCapture(object sender, MouseEventArgs e)
        {
            EndDrag();
        }

        private void EndDrag()
        {
            DragArmed = false;
            DragStarted = false;
            if (Mouse.Captured == Rec_BG) Rec_BG.ReleaseMouseCapture();
        }

        #region stack shape and movement
        /// <summary>True while this note is part of a collapsed pile.</summary>
        internal bool IsStacked => NoteGroups.IsStacked(this);

        /// <summary>
        /// Move the window, optionally animated. Every move clears a running animation first,
        /// otherwise the animated value keeps overriding Left/Top and the note would jump back.
        /// </summary>
        internal void MoveTo(double left, double top, bool animate = true)
        {
            CancelMoveAnimations();
            if (!animate) {
                Left = left;
                Top = top;
                return;
            }
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = new Duration(TimeSpan.FromMilliseconds(220));
            var targetX = left;
            var targetY = top;
            var ax = new DoubleAnimation(left, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            var ay = new DoubleAnimation(top, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            ax.Completed += (s, e) => { BeginAnimation(LeftProperty, null); SetValue(LeftProperty, targetX); };
            ay.Completed += (s, e) => { BeginAnimation(TopProperty, null); SetValue(TopProperty, targetY); };
            BeginAnimation(LeftProperty, ax);
            BeginAnimation(TopProperty, ay);
        }

        internal void CancelMoveAnimations()
        {
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
        }

        /// <summary>
        /// Shrink the note to a header strip so it can act as a tab of a pile. The real size stays
        /// in Win_Size, so un-stacking restores it.
        /// </summary>
        internal void SetTabShape(double width)
        {
            TabShaped = true;
            MinHeight = NoteGroups.TabHeight;
            if (Math.Abs(Width - width) > 0.5) Width = width;
            if (Math.Abs(Height - NoteGroups.TabHeight) > 0.5) Height = NoteGroups.TabHeight;
            Grip_Resize.Visibility = Visibility.Collapsed;
        }

        internal void RestoreFreeShape()
        {
            //only a note that is currently a tab has anything to restore; calling this on the
            //front note of a pile would fight a live resize
            if (!TabShaped) return;
            TabShaped = false;
            MinHeight = 120;
            var size = CurrentSetting.Win_Size;
            if (size.Width > 0 && Math.Abs(Width - size.Width) > 0.5) Width = size.Width;
            if (size.Height > 0 && Math.Abs(Height - size.Height) > 0.5) Height = size.Height;
            //a hidden pile has nothing to grab
            if (!DockedTo.Docked()) Grip_Resize.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// Mark the note as hidden at an edge or free again, without running the single-note dock
        /// animation: a pile is moved as a whole by NoteGroups.
        /// </summary>
        internal void SetPileDockState(DockStatus side, bool animate)
        {
            BeginAnimation(DockedToProperty, null);
            BeginAnimation(OpacityProperty, null);
            //the pile owns its edge, so a member never remembers one itself
            LastDockedTo = DockStatus.None;
            //a hidden pile has to stay reachable: every member must sit above other windows,
            //whatever its own auto dock setting says
            Topmost = side.Docked() || CurrentSetting.AutoDock;
            WinAPI.SetTopmost(this, side.Docked() || CurrentSetting.AutoDock);
            DockedTo = side;

            var target = side.Docked() ? 0.4 : 1d;
            if (!animate) {
                Opacity = target;
                return;
            }
            var fade = new DoubleAnimation(target, new Duration(TimeSpan.FromMilliseconds(300)));
            fade.Completed += (s, e) => {
                BeginAnimation(OpacityProperty, null);
                Opacity = target;
            };
            BeginAnimation(OpacityProperty, fade);
        }

        /// <summary>
        /// True when nothing is being done with this note, so the pile it belongs to may hide again.
        /// </summary>
        internal bool CanAutoDock()
        {
            if (IsResizing) return false;
            if (Win_Main.IsMouseOver || Win_Main.IsStylusOver) return false;
            if (RTB_Main.IsKeyboardFocusWithin || TB_Md.IsKeyboardFocusWithin) return false;
            if (App.FormatWindow != null && App.FormatWindow.MainWin == this && App.FormatWindow.Opacity != 0) return false;
            if (App.SearchWindow != null && App.SearchWindow.MainWin == this && App.SearchWindow.Opacity != 0) return false;
            if (App.OptionsWindow != null && App.OptionsWindow.MainWin == this && App.OptionsWindow.Opacity != 0) return false;
            if (App.GroupWindow != null && App.GroupWindow.MainWin == this && App.GroupWindow.IsVisible) return false;
            return true;
        }

        /// <summary>
        /// Detach the note from any screen edge and forget the edge, so auto dock cannot pull a
        /// stacked note away from its pile.
        /// </summary>
        internal void LeaveDock()
        {
            DockTimer?.Stop(); DockTimer = null;
            UndockTimer?.Stop(); UndockTimer = null;
            PeekTimer?.Stop(); PeekTimer = null;
            BeginAnimation(DockedToProperty, null);
            BeginAnimation(OpacityProperty, null);
            CancelMoveAnimations();
            Opacity = 1;
            DockedTo = DockStatus.None;
            LastDockedTo = DockStatus.None;
            CurrentSetting.DockedTo = 0;
        }
        #endregion

        /// <summary>
        /// True when the click originated in a control that handles the mouse itself
        /// (text boxes, buttons, the markdown preview), i.e. it must not start a window drag.
        /// </summary>
        private bool IsInteractiveSource(object originalSource)
        {
            var node = originalSource as DependencyObject;
            while (node != null && node != Rec_BG) {
                if (node is Control) return true;
                node = node is Visual || node is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
            return false;
        }

        #region Resize grip
        private bool Resizing;
        private Point ResizeOrigin;
        private Size ResizeStart;

        private void Grip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            //handled, so the card never arms a window drag while the size changes
            e.Handled = true;
            Resizing = true;
            IsResizing = true; //keeps the auto dock away while the size changes
            ResizeOrigin = e.GetPosition(this);
            ResizeStart = new Size(Width, Height);
            Grip_Resize.CaptureMouse();
        }

        private void Grip_MouseMove(object sender, MouseEventArgs e)
        {
            if (!Resizing || e.LeftButton != MouseButtonState.Pressed) return;
            var pos = e.GetPosition(this);
            Width = Math.Max(MinWidth, ResizeStart.Width + (pos.X - ResizeOrigin.X));
            Height = Math.Max(MinHeight, ResizeStart.Height + (pos.Y - ResizeOrigin.Y));
        }

        private void Grip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            EndResize();
        }

        private void Grip_LostMouseCapture(object sender, MouseEventArgs e)
        {
            EndResize();
        }

        private void EndResize()
        {
            if (!Resizing) return;
            Resizing = false;
            IsResizing = false;
            if (Mouse.Captured == Grip_Resize) Grip_Resize.ReleaseMouseCapture();
            //persist the new size with the next save. A tab of a pile must not overwrite the real
            //size with its header strip.
            if (!TabShaped) CurrentSetting.Win_Size = new Size(Width, Height);
            SaveCountDown = SaveCountDownValue;
        }
        #endregion
        #endregion

        /// <summary>
        /// Calls SaveNote on the UI thread after CoundDown.
        /// </summary>
        private void SaveNoteThread()
        {
            while (true) {
                while (SaveCountDown <= 0) {
                    if (SaveCountDownCancel.IsCancellationRequested) return;
                    Thread.Sleep(1000);
                }
                while (SaveCountDown > 0) {
                    if (SaveCountDownCancel.IsCancellationRequested) return;
                    Thread.Sleep(500);
                    SaveCountDown -= 500;
                }

                bool isUIthread = Dispatcher.CheckAccess();
                if (isUIthread) SaveNote(this);
                else Dispatcher.Invoke(() => SaveNote(this));
            }
        }

        public async Task Close(bool dontSave = false)
        {
            if (!dontSave) {
                //a stacked note does not own its position or size: the pile does. Writing them here
                //would overwrite the real size with the tab strip and lose the free position.
                if (!IsStacked) {
                    CurrentSetting.Win_Pos = new Point(Left, Top);
                    CurrentSetting.Win_Size = new Size(Width, Height);
                }
                CurrentSetting.DockedTo = (int)LastDockedTo;

                //save per-note, app settings and contents to file
                var exMsg = SaveNote(this);
                if (exMsg != null &&
                    MsgBox(
                        body: exMsg + "\r\n" + (string)App.Res["msgbox_not_saved_confirm"],
                        button: MessageBoxButton.YesNo,
                        image: MessageBoxImage.Exclamation) != MessageBoxResult.Yes) {
                    return;
                }
            }

            //cleaning up
            SaveCountDownCancel.Cancel();
            PeekTimer?.Stop(); PeekTimer = null;
            CurrentSetting.PropertyChanged -= CurrentSetting_PropertyChanged;
            App.MainWindows.Remove(this);
            //close the panel that belongs to this note, and let the pile close the gap
            if (App.GroupWindow != null && App.GroupWindow.MainWin == this) App.GroupWindow.Close();
            NoteGroups.OnNoteClosed(this);
            await SaveNoteTask;
            base.Close();
        }

        private void Win_Main_Loaded(object sender, RoutedEventArgs e)
        {
            //soft fade in, so a note appearing at the screen edge does not pop
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(160))) {
                FillBehavior = FillBehavior.Stop
            });

            //check and merge previous settings
            Setting.Upgrade();

            //create tray icon so you can still use the app when notes fail to load
            if (App.TrayIcon == null) {
                using (var stream = Application.GetResourceStream(new Uri("pack://application:,,,/DesktopNote;component/Resources/stickynote.ico")).Stream) {
                    App.TrayIcon = new TaskbarIcon {
                        Icon = new System.Drawing.Icon(stream),
                        ToolTipText = nameof(DesktopNote),
                        ContextMenu = (ContextMenu)Resources["TrayMenu"],
                    };
                }

                //tray icon double click
                App.TrayIcon.TrayMouseDoubleClick += TrayIcon_TrayMouseDoubleClick;
            }

            //load settings and content
            if (CurrentSetting.Flags.HasFlag(Setting.NoteFlag.Existing) && !LoadNote(this)) {
                Close(true); return;
            }

            //save when settings changed
            CurrentSetting.PropertyChanged += CurrentSetting_PropertyChanged;

            //apply settings
            Width = CurrentSetting.Win_Size.Width;
            Height = CurrentSetting.Win_Size.Height;
            Left = CurrentSetting.Win_Pos.X;
            Top = CurrentSetting.Win_Pos.Y;
            Topmost = CurrentSetting.AutoDock;

            LastDockedTo = (DockStatus)CurrentSetting.DockedTo;
            //a pile owns its edge, so a member never restores one of its own
            if (IsStacked) LastDockedTo = DockStatus.None;
            //DockedTo = DockStatus.None;
            RTB_Main.FontFamily = new FontFamily(CurrentSetting.Font);
            RTB_Main.Foreground = new SolidColorBrush(CurrentSetting.FontColor);
            RTB_Main.CaretBrush = new SolidColorBrush(CurrentSetting.FontColor);
            RTB_Main.Background = new SolidColorBrush(CurrentSetting.BackColor);
            ApplyPalette();

            if (App.FormatWindow == null) {
                App.FormatWindow = new Win_Format(this);
                ((Xceed.Wpf.Toolkit.ColorPicker)App.FormatWindow.CP_Font.Content).SelectedColor = CurrentSetting.FontColor;
                ((Xceed.Wpf.Toolkit.ColorPicker)App.FormatWindow.CP_Back.Content).SelectedColor = CurrentSetting.BackColor;

                //add fonts to menu
                foreach (var f in Fonts.SystemFontFamilies) {
                    var mi = new ComboBoxItem {
                        Content = f.Source,
                        FontFamily = f,
                        FontSize = FontSize + 4,
                        ToolTip = f.Source
                    };
                    App.FormatWindow.CB_Font.Items.Add(mi);
                    if (f.Source == CurrentSetting.Font) mi.IsSelected = true;
                }
                App.FormatWindow.CB_Font.Items.SortDescriptions.Add(new SortDescription("Content", ListSortDirection.Ascending));
            }

            //reset dependency property values saved explicitly
            //this is to reduce format inconsistency across reloads
            if (RTB_Main.Document.Blocks.Count > 0) {
                RTB_Main.FontSize = RTB_Main.Document.Blocks.FirstBlock.FontSize;
                foreach (var b in RTB_Main.Document.Blocks) {
                    //unify font for new paragraghs. otherwise wont be able to change fonts after reload.
                    //doesnt affect specifically set font sizes in Inlines & Run.
                    b.ClearValue(TextElement.FontSizeProperty);
                    b.ClearValue(TextElement.FontFamilyProperty);
                    b.ClearValue(TextElement.ForegroundProperty);
                    b.ClearValue(TextElement.BackgroundProperty);
                }

                //reset Padding on List
                foreach (var block in RTB_Main.Document.Blocks) {
                    resetPadding(block);
                }
            }

            //without the below two lines, Load actions can be undone.
            RTB_Main.IsUndoEnabled = false;
            RTB_Main.IsUndoEnabled = true;

            //restore the docked state that was saved with the note. The saved position is already the
            //docked one, but guessing from the position fails after a resolution or monitor change,
            //so use the remembered side instead and let DockToSide compute the offset again.
            if (CurrentSetting.AutoDock) {
                if (LastDockedTo.Docked())
                    Dispatcher.BeginInvoke(new Action(() => DockToSide()), DispatcherPriority.Loaded);
                else
                    //no remembered edge: snap when the note was left sitting on one, and rescue it
                    //when the saved position no longer fits the current monitor setup
                    Task.Run(() => {
                        Thread.Sleep(2000);
                        Dispatcher.Invoke(() => { EnsureOnScreen(); DockToSide(true); });
                    });
            }
            else
                Dispatcher.BeginInvoke(new Action(EnsureOnScreen), DispatcherPriority.Background);

            //start save note thread
            SaveNoteTask = Task.Run(SaveNoteThread, SaveCountDownCancel.Token);

            //add hook
            var source = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
            source.AddHook(WndProc);

            //update stuff
            if (!Setting.NoteList.Contains(CurrentSetting.Doc_Location)) {
                Setting.NoteList.Add(CurrentSetting.Doc_Location);
                Setting.Save();
            }
            App.MainWindows.Add(this);

            //markdown view (loaded notes already know their format)
            if (CurrentSetting.Format == Setting.NoteFormat.Markdown && view == NoteView.Rich)
                view = NoteView.MarkdownPreview;
            SizeChanged += Win_Main_SizeChanged;
            ApplyView();
        }

        private double lastPreviewWidth;

        private void Win_Main_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            //resizing the front note of a pile resizes the tabs behind it
            if (IsStacked && NoteGroups.IsFront(this)) NoteGroups.SyncShape(CurrentSetting.Group);
            if (view != NoteView.MarkdownPreview) return;
            var w = FDV_Preview.ActualWidth;
            if (Math.Abs(w - lastPreviewWidth) < 12) return;
            lastPreviewWidth = w;
            RenderPreview();
        }

        private void CurrentSetting_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            SaveCountDown = SaveCountDownValue;
            if (e.PropertyName == nameof(Setting.AutoDock)) {
                DockTimer?.Stop(); DockTimer = null;
                UndockTimer?.Stop(); UndockTimer = null;
                PeekTimer?.Stop(); PeekTimer = null;
            }
            else if (e.PropertyName == nameof(Setting.PaperColor)) {
                ApplyPalette();
                if (view == NoteView.MarkdownPreview) RenderPreview();
            }
            else if (e.PropertyName == nameof(Setting.Doc_Location)) {
                UpdateTitle();
            }
            else if (e.PropertyName == nameof(Setting.Group)) {
                UpdateGroupChip();
            }
        }

        private void resetPadding(TextElement ele)
        {
            switch (ele) {
                case List lst:
                    lst.ClearValue(Block.PaddingProperty);
                    foreach (var lstItem in lst.ListItems) {
                        resetPadding(lstItem);
                    }
                    break;
                case ListItem lstItem:
                    foreach (var blk in lstItem.Blocks) {
                        resetPadding(blk);
                    }
                    break;
            }
        }

        /// <summary>
        /// Bring the note back into the visible work area. Docking and monitor changes can leave it
        /// almost entirely off screen, which looks exactly like the app failed to start.
        /// </summary>
        private void EnsureOnScreen()
        {
            //a stacked note is placed by the pile, not by its own saved position
            if (IsStacked) return;
            var work = new GetCurrentMonitor().GetInfo(this);
            var w = ActualWidth > 0 ? ActualWidth : Width;
            var h = ActualHeight > 0 ? ActualHeight : Height;
            var visible = Rect.Intersect(new Rect(Left, Top, w, h), work);

            //a docked note only shows a 15px strip on purpose, so a small overlap is fine as long
            //as the user is coming from a second launch; go centre-screen only when it is truly lost
            if (!visible.IsEmpty && visible.Width >= 40 && visible.Height >= 40) return;

            App.Log($"note was off screen at ({Left},{Top}) {w}x{h}, moving back to the work area");
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Left = work.Left + (work.Width - w) / 2;
            Top = work.Top + (work.Height - h) / 2;
        }

        private DispatcherTimer PeekTimer;

        /// <summary>
        /// Reveal the note when the app is started a second time. A docked note is normally just a
        /// 15px strip at the screen edge, so it slides out for a moment and then goes back: the
        /// docked state is kept, otherwise the note would have to be dragged to the edge again
        /// after every launch.
        /// </summary>
        private void ShowOnSecondLaunch()
        {
            //a pile is always on screen, so there is nothing to reveal - unless it is hidden at an
            //edge, in which case it slides out for a moment like a single docked note
            if (IsStacked) {
                if (NoteGroups.IsDocked(CurrentSetting.Group)) NoteGroups.PeekStack(CurrentSetting.Group);
                else NoteGroups.BringToFront(this);
                Activate();
                return;
            }
            if (!LastDockedTo.Docked() || !CurrentSetting.AutoDock) {
                //nothing to go back to: undock if needed and make sure it is really reachable
                if (DockedTo.Docked()) {
                    UnDock();
                    DockTimer?.Stop();
                    DockTimer = null;
                }
                Activate();
                EnsureOnScreen();
                return;
            }

            PeekFromDock();
        }

        /// <summary>
        /// Slide a docked note fully into the work area, wait a moment, then dock it back to the
        /// same edge. LastDockedTo is left untouched, so the note stays pinned.
        /// </summary>
        private void PeekFromDock()
        {
            //already peeking (e.g. a third launch): just keep it visible a bit longer
            if (PeekTimer != null) {
                PeekTimer.Stop();
                PeekTimer.Start();
                return;
            }

            var work = new GetCurrentMonitor().GetInfo(this);
            var w = ActualWidth > 0 ? ActualWidth : Width;
            var h = ActualHeight > 0 ? ActualHeight : Height;
            var side = LastDockedTo;
            double toval;
            DependencyProperty tgtpro;

            switch (side) {
                case DockStatus.Left:
                    toval = work.Left;
                    tgtpro = LeftProperty;
                    Top = Math.Max(work.Top, Math.Min(Top, work.Bottom - h));
                    break;
                case DockStatus.Right:
                    toval = work.Right - w;
                    tgtpro = LeftProperty;
                    Top = Math.Max(work.Top, Math.Min(Top, work.Bottom - h));
                    break;
                case DockStatus.Top:
                    toval = work.Top;
                    tgtpro = TopProperty;
                    Left = Math.Max(work.Left, Math.Min(Left, work.Right - w));
                    break;
                case DockStatus.Bottom:
                    toval = work.Bottom - h;
                    tgtpro = TopProperty;
                    Left = Math.Max(work.Left, Math.Min(Left, work.Right - w));
                    break;
                default:
                    return;
            }

            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            BeginAnimation(OpacityProperty, null);

            var target = tgtpro;
            var value = toval;
            var move = new DoubleAnimation(toval, new Duration(new TimeSpan(0, 0, 0, 0, 260))) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            //write the final position back as a local value, so the note can be docked again from
            //where it actually is instead of jumping back to the old base value
            move.Completed += (s, e) => {
                BeginAnimation(target, null);
                SetValue(target, value);
            };
            var fade = new DoubleAnimation(1, new Duration(new TimeSpan(0, 0, 0, 0, 180)));
            var prop = new ObjectAnimationUsingKeyFrames();
            prop.KeyFrames.Add(new DiscreteObjectKeyFrame(DockStatus.None, KeyTime.FromTimeSpan(new TimeSpan(0, 0, 0))));
            BeginAnimation(tgtpro, move);
            BeginAnimation(OpacityProperty, fade);
            BeginAnimation(DockedToProperty, prop);
            Activate();

            //stay visible long enough to read, then slide back to the edge
            PeekTimer?.Stop();
            PeekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
            PeekTimer.Tick += (s1, e1) => {
                PeekTimer.Stop();
                PeekTimer = null;
                DockToSide();
            };
            PeekTimer.Start();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == SingleInstance.RegisteredWM) {
                //a second launch means "show me the note". It must NOT clear the docked state:
                //a docked note is supposed to stay docked across launches.
                App.Log("show request from a second instance");
                ShowOnSecondLaunch();
            }
            else if (msg == 0x231) //WM_ENTERSIZEMOVE
                IsResizing = true;
            else if (msg == 0x232) //WM_EXITSIZEMOVE
                IsResizing = false;

            return IntPtr.Zero;
        }


        #region Markdown
        internal enum NoteView { Rich, MarkdownEdit, MarkdownPreview }

        internal string MarkdownSource => TB_Md.Text ?? string.Empty;

        /// <summary>
        /// Called by the loader when the note file holds markdown source.
        /// </summary>
        internal void SetMarkdownContent(string md)
        {
            TB_Md.Text = md ?? string.Empty;
            CurrentSetting.Format = Setting.NoteFormat.Markdown;
            view = NoteView.MarkdownPreview;
            ApplyView();
        }

        private void ApplyView()
        {
            var isMd = CurrentSetting.Format == Setting.NoteFormat.Markdown;
            if (!isMd) view = NoteView.Rich;

            RTB_Main.Visibility = isMd ? Visibility.Collapsed : Visibility.Visible;
            TB_Md.Visibility = isMd && view == NoteView.MarkdownEdit ? Visibility.Visible : Visibility.Collapsed;
            FDV_Preview.Visibility = isMd && view == NoteView.MarkdownPreview ? Visibility.Visible : Visibility.Collapsed;

            Btn_Preview.Visibility = isMd ? Visibility.Visible : Visibility.Collapsed;
            var previewing = view == NoteView.MarkdownPreview;
            Icon_Preview.Visibility = previewing ? Visibility.Visible : Visibility.Collapsed;
            Icon_Edit.Visibility = previewing ? Visibility.Collapsed : Visibility.Visible;
            Btn_Preview.ToolTip = App.Res[previewing ? "tooltip_md_edit" : "tooltip_md_preview"];

            Btn_Mode.Content = isMd ? "MD" : "Aa";
            Btn_Mode.ToolTip = App.Res[isMd ? "tooltip_format_to_rich" : "tooltip_format_to_md"];
            Btn_Mode.SetResourceReference(ForegroundProperty, isMd ? "Note.Accent" : "Note.InkSoft");
            Btn_Mode.SetResourceReference(BackgroundProperty, isMd ? "Note.AccentSoft" : "Note.ChipBg");

            UpdateTitle();
            UpdatePlaceholder();
            UpdateGroupChip();

            if (isMd && view == NoteView.MarkdownPreview) RenderPreview();

            //the floating panel follows the active note, so refresh it when the format changes
            if (App.FormatWindow != null && App.FormatWindow.MainWin == this && App.FormatWindow.Opacity > 0)
                App.FormatWindow.ApplyFormatMode();
        }

        private void UpdateTitle()
        {
            var name = CurrentSetting.Doc_FileName;
            TB_Title.Text = string.IsNullOrWhiteSpace(name) ? (string)App.Res["desktopnote"] : name;
        }

        /// <summary>
        /// The group chip in the header: a colour dot plus the group name, or a neutral label when
        /// the note is not grouped yet.
        /// </summary>
        private void UpdateGroupChip()
        {
            if (Btn_Group == null) return;
            var group = CurrentSetting.Group;
            Btn_Group.ToolTip = App.Res["tooltip_group"];

            if (string.IsNullOrWhiteSpace(group)) {
                TB_Group.Text = (string)App.Res["group_chip_empty"];
                Dot_Group.Fill = (Brush)FindResource("Note.InkFaint");
                Btn_Group.SetResourceReference(ForegroundProperty, "Note.InkFaint");
                Btn_Group.SetResourceReference(BackgroundProperty, "Note.ChipBg");
                return;
            }

            TB_Group.Text = group;
            Dot_Group.Fill = new SolidColorBrush(NoteGroups.ColorOf(group));
            Btn_Group.SetResourceReference(ForegroundProperty, "Note.InkSoft");
            Btn_Group.SetResourceReference(BackgroundProperty, "Note.ChipBg");
        }

        private void Btn_Group_Click(object sender, RoutedEventArgs e)
        {
            //a tab of a pile has to come to the front before its panel can be used
            NoteGroups.BringToFront(this);
            if (App.GroupWindow == null) App.GroupWindow = new Win_Group(this);
            App.GroupWindow.UpdateTargets(this);
            App.GroupWindow.FadeIn();
            App.GroupWindow.Refresh();
        }

        /// <summary>
        /// Shows the save indicator pill; the editors hide it again on the next edit.
        /// </summary>
        internal void SetStatus(string text)
        {
            TB_Status.Text = text;
            BD_Status.Visibility = Visibility.Visible;
        }

        internal void HideStatus()
        {
            BD_Status.Visibility = Visibility.Hidden;
        }

        /// <summary>
        /// An empty rich text note shows a hint instead of a blank card.
        /// </summary>
        private void UpdatePlaceholder()
        {
            if (TB_Placeholder == null) return;
            var empty = RTB_Main.Visibility == Visibility.Visible &&
                        string.IsNullOrWhiteSpace(new TextRange(
                            RTB_Main.Document.ContentStart, RTB_Main.Document.ContentEnd).Text);
            TB_Placeholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RenderPreview()
        {
            var width = FDV_Preview.ActualWidth > 0 ? FDV_Preview.ActualWidth : Math.Max(120d, ActualWidth - 48d);
            lastPreviewWidth = FDV_Preview.ActualWidth;
            var dir = Path.GetDirectoryName(CurrentSetting.Doc_Location);
            var theme = MdTheme.FromPaper(CurrentSetting.PaperColor, mdBaseSize, width, dir);
            FDV_Preview.Document = MarkdownRenderer.Render(MarkdownSource, theme);
        }

        /// <summary>
        /// Recomputes every paper dependent brush from the current paper color,
        /// so the note stays readable on both light and dark papers.
        /// </summary>
        private void ApplyPalette()
        {
            var paper = CurrentSetting.PaperColor;
            var theme = MdTheme.FromPaper(paper, mdBaseSize, 240, null);

            var paperBrush = new SolidColorBrush(paper);
            paperBrush.Freeze();

            Resources["Note.Paper"] = paperBrush;
            Resources["Note.Ink"] = theme.Ink;
            Resources["Note.InkSoft"] = theme.InkSoft;
            Resources["Note.InkFaint"] = theme.InkFaint;
            Resources["Note.Divider"] = theme.Divider;
            Resources["Note.Hairline"] = WithAlpha(theme.Ink, 0x18);
            Resources["Note.Accent"] = theme.Accent;
            Resources["Note.AccentSoft"] = WithAlpha(theme.Accent, 0x26);
            Resources["Note.ChipBg"] = WithAlpha(theme.Ink, 0x12);
            Resources["Note.HoverBg"] = WithAlpha(theme.Ink, 0x1E);
            Resources["Note.ActiveBg"] = WithAlpha(theme.Ink, 0x30);

            //the rich text surface follows the paper too
            RTB_Main.CaretBrush = theme.Accent;
            RTB_Main.SelectionBrush = theme.Accent;
            RTB_Main.SelectionOpacity = 0.26;
            TB_Md.CaretBrush = theme.Accent;
        }

        private static Brush WithAlpha(Brush ink, byte alpha)
        {
            var solid = ink as SolidColorBrush;
            var c = solid != null ? solid.Color : Colors.Black;
            var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        private void ChangeMdFontSize(int delta)
        {
            mdBaseSize = Math.Max(9d, Math.Min(24d, mdBaseSize + delta));
            if (view == NoteView.MarkdownPreview) RenderPreview();
        }

        private void Btn_Preview_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentSetting.Format != Setting.NoteFormat.Markdown) return;
            NoteGroups.BringToFront(this);
            view = view == NoteView.MarkdownPreview ? NoteView.MarkdownEdit : NoteView.MarkdownPreview;
            ApplyView();
            if (view == NoteView.MarkdownEdit) TB_Md.Focus();
        }

        private void Btn_Mode_Click(object sender, RoutedEventArgs e)
        {
            NoteGroups.BringToFront(this);
            ToggleFormat();
        }

        internal void ToggleFormat()
        {
            if (CurrentSetting.Format == Setting.NoteFormat.Markdown) {
                if (Helpers.MsgBox("msgbox_to_rich", button: MessageBoxButton.YesNo, image: MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                ConvertMarkdownToRich();
                CurrentSetting.Format = Setting.NoteFormat.Rich;
                view = NoteView.Rich;
            }
            else {
                if (Helpers.MsgBox("msgbox_to_markdown", button: MessageBoxButton.YesNo, image: MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                ConvertRichToMarkdown();
                CurrentSetting.Format = Setting.NoteFormat.Markdown;
                view = NoteView.MarkdownEdit;
            }

            SaveCountDown = SaveCountDownValue;
            ApplyView();
        }

        private void Btn_More_Click(object sender, RoutedEventArgs e)
        {
            //a tab has to come to the front before its panel can be used
            NoteGroups.BringToFront(this);
            App.FormatWindow.UpdateTargets(this);
            App.FormatWindow.FadeIn();
            if (App.FormatWindow.Opacity == 1) App.FormatWindow.LoadValues();
        }

        internal void ShowMarkdownPreview()
        {
            if (CurrentSetting.Format != Setting.NoteFormat.Markdown) return;
            view = NoteView.MarkdownPreview;
            ApplyView();
        }

        /// <summary>
        /// Freezes the rendered markdown into rich content, so switching back keeps the look.
        /// </summary>
        private void ConvertMarkdownToRich()
        {
            var dir = Path.GetDirectoryName(CurrentSetting.Doc_Location);
            var theme = MdTheme.FromPaper(CurrentSetting.PaperColor, mdBaseSize, Math.Max(120d, ActualWidth - 48d), dir);
            var doc = MarkdownRenderer.Render(MarkdownSource, theme);

            using (var ms = new MemoryStream()) {
                new TextRange(doc.ContentStart, doc.ContentEnd).Save(ms, DataFormats.XamlPackage, true);
                ms.Position = 0;
                var target = new TextRange(RTB_Main.Document.ContentStart, RTB_Main.Document.ContentEnd);
                target.Load(ms, DataFormats.XamlPackage);
            }
        }

        /// <summary>
        /// Markdown has no rich formatting, so only the plain text survives the switch.
        /// </summary>
        private void ConvertRichToMarkdown()
        {
            var text = new TextRange(RTB_Main.Document.ContentStart, RTB_Main.Document.ContentEnd).Text ?? string.Empty;
            TB_Md.Text = text.Replace("\r\n", "\n").TrimEnd('\n');
        }

        private void TB_Md_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TB_Md.IsKeyboardFocusWithin) {
                SaveCountDown = SaveCountDownValue;
                HideStatus();
            }
        }

        /// <summary>
        /// Dropping an image into the source view inserts the markdown image syntax
        /// (the rich editor keeps its old behaviour of embedding the image itself).
        /// </summary>
        private void TB_Md_PreviewDrop(object sender, DragEventArgs e)
        {
            var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (paths == null || paths.Length == 0) return;

            var sb = new StringBuilder();
            foreach (var path in paths) {
                var ext = Path.GetExtension(path) ?? string.Empty;
                switch (ext.ToLowerInvariant()) {
                    case ".png": case ".jpg": case ".jpeg": case ".bmp":
                    case ".gif": case ".tif": case ".tiff": case ".ico":
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append("![](").Append(path).Append(')');
                        break;
                }
            }
            if (sb.Length == 0) return;

            MdInsertSnippet(sb.ToString());
            e.Handled = true;
        }

        private void TB_Md_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            ChangeMdFontSize(e.Delta > 0 ? 1 : -1);
        }

        private void FDV_Preview_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            ChangeMdFontSize(e.Delta > 0 ? 1 : -1);
        }

        private void FDV_Preview_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            //double click the rendered note to keep typing
            if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2) return;
            view = NoteView.MarkdownEdit;
            ApplyView();
            TB_Md.Focus();
            e.Handled = true;
        }

        private void TB_Md_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control) {
                switch (e.Key) {
                    case Key.B: MdWrapSelection("**", "**", "粗体"); e.Handled = true; break;
                    case Key.I: MdWrapSelection("*", "*", "斜体"); e.Handled = true; break;
                    case Key.D: MdWrapSelection("~~", "~~", "删除线"); e.Handled = true; break;
                    case Key.E: MdWrapSelection("`", "`", "代码"); e.Handled = true; break;
                    case Key.K: MdWrapSelection("[", "](https://)", "链接"); e.Handled = true; break;
                    case Key.Enter:
                        view = NoteView.MarkdownPreview;
                        ApplyView();
                        e.Handled = true;
                        break;
                }
            }
        }

        #region markdown editing helpers (used by the floating panel)
        internal void MdWrapSelection(string left, string right, string placeholder = null)
        {
            var text = TB_Md.Text ?? string.Empty;
            var start = TB_Md.SelectionStart;
            var len = TB_Md.SelectionLength;
            var inner = len > 0 ? TB_Md.SelectedText : (placeholder ?? string.Empty);

            TB_Md.Text = text.Substring(0, start) + left + inner + right + text.Substring(start + len);
            TB_Md.SelectionStart = start + left.Length;
            TB_Md.SelectionLength = inner.Length;
            TB_Md.Focus();
        }

        /// <summary>
        /// Prefixes every selected line (or the caret line) with <paramref name="prefix"/>.
        /// Running it twice removes the prefix again.
        /// </summary>
        internal void MdPrefixSelectedLines(string prefix)
        {
            var text = TB_Md.Text ?? string.Empty;
            var selStart = TB_Md.SelectionStart;
            var selLen = TB_Md.SelectionLength;

            var from = selLen > 0 ? selStart : LineStart(text, selStart);
            var to = selLen > 0 ? selStart + selLen : LineEnd(text, selStart);

            var lines = text.Substring(from, to - from).Split('\n');
            var already = lines.Length > 0 && lines.All(l => l.TrimStart().StartsWith(prefix, StringComparison.Ordinal));

            var sb = new StringBuilder();
            for (var i = 0; i < lines.Length; i++) {
                if (i > 0) sb.Append('\n');
                if (already) {
                    var idx = lines[i].IndexOf(prefix, StringComparison.Ordinal);
                    sb.Append(idx >= 0 ? lines[i].Remove(idx, prefix.Length) : lines[i]);
                }
                else {
                    sb.Append(prefix).Append(lines[i]);
                }
            }

            var replaced = sb.ToString();
            TB_Md.Text = text.Substring(0, from) + replaced + text.Substring(to);
            TB_Md.SelectionStart = from;
            TB_Md.SelectionLength = replaced.Length;
            TB_Md.Focus();
        }

        internal void MdInsertSnippet(string snippet)
        {
            var text = TB_Md.Text ?? string.Empty;
            var caret = TB_Md.CaretIndex;
            var lead = caret > 0 && text[caret - 1] != '\n' ? "\n" : string.Empty;

            TB_Md.Text = text.Substring(0, caret) + lead + snippet + text.Substring(caret);
            TB_Md.CaretIndex = caret + lead.Length + snippet.Length;
            TB_Md.Focus();
        }

        internal void MdInsertCodeBlock()
        {
            var text = TB_Md.Text ?? string.Empty;
            var start = TB_Md.SelectionStart;
            var len = TB_Md.SelectionLength;
            var inner = len > 0 ? TB_Md.SelectedText : string.Empty;

            var block = "\n```\n" + inner + "\n```\n";
            TB_Md.Text = text.Substring(0, start) + block + text.Substring(start + len);
            TB_Md.CaretIndex = start + 5;
            TB_Md.Focus();
        }

        private static int LineStart(string text, int index)
        {
            if (index <= 0) return 0;
            var i = index - 1;
            while (i >= 0 && text[i] != '\n') i--;
            return i + 1;
        }

        private static int LineEnd(string text, int index)
        {
            var i = index;
            while (i < text.Length && text[i] != '\n') i++;
            return i;
        }
        #endregion
        #endregion

        #region TrayIcon Events
        private void TM_Exit_Click(object sender, RoutedEventArgs e)
        {
            App.Quit();
        }

        private void TM_ResetPos_Click(object sender, RoutedEventArgs e)
        {
            //a pile owns the position of its notes, so spread everything out first
            NoteGroups.UnstackAll();
            App.CurrScrnRect = new GetCurrentMonitor().GetInfo(this);
            var i = 0;
            foreach (var win in App.MainWindows) {
                var delta = i * 20;
                win.BeginAnimation(LeftProperty, null); //might be required to change position.
                win.BeginAnimation(TopProperty, null);
                win.BeginAnimation(DockedToProperty, null);
                win.BeginAnimation(OpacityProperty, null);
                win.Top = App.CurrScrnRect.Top + delta;
                win.Left = App.CurrScrnRect.Left + +delta;
                win.DockedTo = DockStatus.None;
                win.LastDockedTo = DockStatus.None;
                i += 1;
            }
        }

        private void TM_NewNote_Click(object sender, RoutedEventArgs e)
        {
            NewNote();
        }

        private void TM_OpenNote_Click(object sender, RoutedEventArgs e)
        {
            //OpenFileDialog needs at least one loaded parent window
            if (App.MainWindows.Count == 0) return;
            var visWin = App.MainWindows.Find(w => PresentationSource.FromVisual(w) != null);
            if (visWin == null) return;
            //using the last opened location
            var path = OpenFileDialog(visWin, false);
            if (path == null) return;
            OpenNote(path)?.Show();
        }

        private void TrayIcon_TrayMouseDoubleClick(object sender, RoutedEventArgs e)
        {
            foreach (var win in App.MainWindows) {
                win.Activate();
                win.UnDock();
            }
        }

        private void TM_StackAll_Click(object sender, RoutedEventArgs e)
        {
            NoteGroups.StackAll();
        }

        private void TM_UnstackAll_Click(object sender, RoutedEventArgs e)
        {
            NoteGroups.UnstackAll();
        }
        #endregion
    }
}
