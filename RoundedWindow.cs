//using System;
//using System.Collections.Generic;
//using System.Linq;
//using System.Text;
using System.Threading.Tasks;
using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.ComponentModel;

namespace DesktopNote
{
    public class RectConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            //parameter is the clipped width to preserve
            var offset = 0d; var thickness = 20d;
            if (parameter is string paraStr) {
                var paraAry = paraStr.Split(',', ' ');
                if (paraAry.Length > 0) offset = double.Parse(paraAry[0]);
                if (paraAry.Length > 1) thickness = double.Parse(paraAry[1]);
            }
            var width = (double)values[0];
            var height = (double)values[1];
            return new Rect(new Point(-offset, -offset), new Point(width + offset - thickness, height + offset - thickness));//20是两边空隙总和
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class RoundedWindow : Window
    {
        public enum CloseBehaviors { Close, Hide, FadeOutAndHide, FadeOutAndClose }

        #region Properties
        /// <summary>
        /// Get or set the background of the rounded rectangle.
        /// </summary>
        public new Brush Background
        {
            get { return (Brush)GetValue(BackgroundProperty); }
            set { SetValue(BackgroundProperty, value); }
        }
        public static readonly new DependencyProperty BackgroundProperty =
            DependencyProperty.Register("Background", typeof(Brush), typeof(RoundedWindow), new PropertyMetadata(new SolidColorBrush(Color.FromRgb(255, 247, 197))));


        public bool ButtonCloseVisible
        {
            get { return (bool)GetValue(ButtonCloseVisibleProperty); }
            set { SetValue(ButtonCloseVisibleProperty, value); }
        }
        public static readonly DependencyProperty ButtonCloseVisibleProperty =
            DependencyProperty.Register("ButtonCloseVisible", typeof(bool), typeof(RoundedWindow), new PropertyMetadata(true));


        public bool ButtonMaxVisible
        {
            get { return (bool)GetValue(ButtonMaxVisibleProperty); }
            set { SetValue(ButtonMaxVisibleProperty, value); }
        }
        public static readonly DependencyProperty ButtonMaxVisibleProperty =
            DependencyProperty.Register("ButtonMaxVisible", typeof(bool), typeof(RoundedWindow), new PropertyMetadata(false));


        public bool ButtonMinVisible
        {
            get { return (bool)GetValue(ButtonMinVisibleProperty); }
            set { SetValue(ButtonMinVisibleProperty, value); }
        }
        public static readonly DependencyProperty ButtonMinVisibleProperty =
            DependencyProperty.Register("ButtonMinVisible", typeof(bool), typeof(RoundedWindow), new PropertyMetadata(false));


        public CloseBehaviors CloseBehavior
        {
            get { return (CloseBehaviors)GetValue(CloseBehaviorProperty); }
            set { SetValue(CloseBehaviorProperty, value); }
        }
        public static readonly DependencyProperty CloseBehaviorProperty =
            DependencyProperty.Register("CloseBehavior", typeof(CloseBehaviors), typeof(RoundedWindow), new PropertyMetadata(CloseBehaviors.FadeOutAndClose));

        /// <summary>
        /// If set to false, keyboard focus will be set to the owner when the window gets focus.
        /// </summary>
        public new bool Focusable
        {
            get { return (bool)GetValue(FocusableProperty); }
            set { SetValue(FocusableProperty, value); }
        }
        public static readonly new DependencyProperty FocusableProperty =
            DependencyProperty.Register("Focusable", typeof(bool), typeof(RoundedWindow), new PropertyMetadata(true));

        /// <summary>
        /// This maps to the RenderTransformOrigin property of BackgroundGrid.
        /// </summary>
        public Point RenderTransformOrigin_BG
        {
            get { return (Point)GetValue(RenderTransformOrigin_BGProperty); }
            set { SetValue(RenderTransformOrigin_BGProperty, value); }
        }
        public static readonly DependencyProperty RenderTransformOrigin_BGProperty =
            DependencyProperty.Register("RenderTransformOrigin_BG", typeof(Point), typeof(RoundedWindow), new PropertyMetadata(new Point(0d, 0d)));


        public double CornerRadius
        {
            get { return (double)GetValue(CornerRadiusProperty); }
            set { SetValue(CornerRadiusProperty, value); }
        }
        public static readonly DependencyProperty CornerRadiusProperty =
            DependencyProperty.Register("CornerRadius", typeof(double), typeof(RoundedWindow), new PropertyMetadata(8d));


        #endregion


        static RoundedWindow()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(RoundedWindow), new FrameworkPropertyMetadata(typeof(RoundedWindow)));
        }

        public static readonly RoutedEvent FadingInEvent = EventManager.RegisterRoutedEvent("FadingIn", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(RoundedWindow));
        public event RoutedEventHandler FadingIn
        {
            add
            {
                AddHandler(FadingInEvent, value);
            }
            remove
            {
                RemoveHandler(FadingInEvent, value);
            }
        }

        public static readonly RoutedEvent FadingOutEvent = EventManager.RegisterRoutedEvent("FadingOut", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(RoundedWindow));
        public event RoutedEventHandler FadingOut
        {
            add
            {
                AddHandler(FadingOutEvent, value);
            }
            remove
            {
                RemoveHandler(FadingOutEvent, value);
            }
        }



        public RoundedWindow()
        {
            AllowsTransparency = true;
            WindowStyle = WindowStyle.None;
            base.Background = null;
        }

        /// <summary>
        /// This is a grid on which the scaling animations are applied.
        /// </summary>
        internal Grid BackgroundGrid { get; set; }

        //A FadeOut has to finish on the dispatcher thread. Task.Run + Hide() looks
        //equivalent but throws a thread-affinity exception, leaving the panel stuck
        //open. The generation token also lets FadeIn cancel a pending FadeOut.
        private bool _isFadingOut;
        private int _fadeGeneration;

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            BackgroundGrid = (Grid)GetTemplateChild("Grid_Main");

            Button minimizeButton = GetTemplateChild("minimizeButton") as Button;
            if (minimizeButton != null) minimizeButton.Click += MinimizeClick;

            Button restoreButton = GetTemplateChild("restoreButton") as Button;
            if (restoreButton != null) restoreButton.Click += RestoreClick;

            Button closeButton = GetTemplateChild("closeButton") as Button;
            if (closeButton != null) closeButton.Click += CloseClick;

            if (!Focusable && Owner != null)
            {
                PreviewGotKeyboardFocus += (object sender, KeyboardFocusChangedEventArgs e) =>
                {
                    e.Handled = true;
                    var o = sender as Window;
                    if (o != null && o != this) o.Focus();
                };
            }
        }

        #region Click Events
        protected void MinimizeClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        protected void RestoreClick(object sender, RoutedEventArgs e)
        {
            WindowState = (WindowState == WindowState.Normal) ? WindowState.Maximized : WindowState.Normal;
        }

        protected void CloseClick(object sender, RoutedEventArgs e)
        {
            //make sure the scale animation ends at the top right corner when close is clicked.
            RenderTransformOrigin_BG = new Point(1d, 0d);
            Close();
        }
        #endregion

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            switch (CloseBehavior)
            {
                case CloseBehaviors.Close:
                    break;
                case CloseBehaviors.FadeOutAndClose:
                    e.Cancel = true;
                    FadeOut(true);
                    break;
                case CloseBehaviors.FadeOutAndHide:
                    e.Cancel = true;
                    FadeOut();
                    break;
                case CloseBehaviors.Hide:
                    e.Cancel = true;
                    Hide();
                    break;
            }
        }

        /// <summary>
        /// Show the window without fading animation.
        /// </summary>
        public new void Show()
        {
            base.Show();
            //ensure the contents are visible when not using fading animation.
            BackgroundGrid.RenderTransform = new ScaleTransform(1d, 1d);
            Opacity = 1;
        }

        /// <summary>
        /// Fade in the window at mouse position. Or the specified Left and Top position.
        /// If the window is already faded in, move the window to the new position. In this case the FadingInEvent will not be raised.
        /// </summary>
        public void FadeIn(double left = double.NaN, double top = double.NaN)
        {
            //If the user reopens the palette while it is fading out, cancel the
            //pending Hide/Close and restart the entrance animation cleanly.
            bool restartFade = _isFadingOut || Opacity < 0.001;
            _isFadingOut = false;
            _fadeGeneration++;

            if (restartFade) {
                BeginAnimation(OpacityProperty, null);
                Opacity = 0d;
            }

            if (!IsLoaded) base.Show();//how to call something similar to initializecomponent?

            //SizeToContent windows only report a real size after a layout pass, and the clamp
            //below is meaningless with an ActualWidth/Height of 0.
            UpdateLayout();
            var w = ActualWidth;
            var h = ActualHeight;
            if (w <= 0 || h <= 0) {
                Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                w = DesiredSize.Width;
                h = DesiredSize.Height;
            }

            var source = PresentationSource.FromVisual(this);
            var fromDevice = source?.CompositionTarget?.TransformFromDevice;
            var toDevice = source?.CompositionTarget?.TransformToDevice;
            Point realpos;
            double originX = 0d, originY = 0d;

            if (left.Equals(double.NaN) || top.Equals(double.NaN))//nan==nan returns false.
            {
                //read the cursor from win32 instead of WPF: this window may be hidden, in which
                //case Mouse.GetPosition(this) is relative to a window that is not on screen.
                WinAPI.POINT cursor;
                if (!WinAPI.TryGetCursorPos(out cursor)) {
                    var center = ToDevice(toDevice, new Point(Left + w / 2, Top + h / 2));
                    cursor = new WinAPI.POINT { X = (int)center.X, Y = (int)center.Y };
                }

                var work = WinAPI.GetWorkAreaAt(cursor);
                //work area corners in device-independent units
                var workTopLeft = ToDip(fromDevice, new Point(work.Left, work.Top));
                var workBottomRight = ToDip(fromDevice, new Point(work.Right, work.Bottom));
                realpos = ToDip(fromDevice, new Point(cursor.X, cursor.Y));

                //prefer growing right/down from the cursor; flip to the other side when the
                //panel would not fit, so it stays near the pointer instead of jumping away
                if (realpos.X + w > workBottomRight.X) { originX = 1d; realpos.X -= w; }
                if (realpos.Y + h > workBottomRight.Y) { originY = 1d; realpos.Y -= h; }

                realpos.X = Clamp(realpos.X, workTopLeft.X, workBottomRight.X - w);
                realpos.Y = Clamp(realpos.Y, workTopLeft.Y, workBottomRight.Y - h);
                RenderTransformOrigin_BG = new Point(originX, originY);
            }
            else
            {
                //the requested position is in DIP, but the monitor lookup needs physical pixels
                var devicePos = ToDevice(toDevice, new Point(left, top));
                var work = WinAPI.GetWorkAreaAt(new WinAPI.POINT { X = (int)devicePos.X, Y = (int)devicePos.Y });
                var workTopLeft = ToDip(fromDevice, new Point(work.Left, work.Top));
                var workBottomRight = ToDip(fromDevice, new Point(work.Right, work.Bottom));

                realpos = new Point(
                    Clamp(left, workTopLeft.X, workBottomRight.X - w),
                    Clamp(top, workTopLeft.Y, workBottomRight.Y - h));
            }

            if (restartFade)
            {
                Left = realpos.X;
                Top = realpos.Y;
                if (!IsVisible) base.Show();
                Opacity = 0d;
                RaiseEvent(new RoutedEventArgs(FadingInEvent));
            }
            else
            {
                //move window to the new cursor location
                var easefunc = new CubicEase() { EasingMode = EasingMode.EaseInOut };
                var anim_move_x = new DoubleAnimation(realpos.X, new Duration(new TimeSpan(0, 0, 0, 0, 300)), FillBehavior.Stop) { EasingFunction = easefunc };
                var anim_move_y = new DoubleAnimation(realpos.Y, new Duration(new TimeSpan(0, 0, 0, 0, 300)), FillBehavior.Stop) { EasingFunction = easefunc };
                BeginAnimation(LeftProperty, anim_move_x);
                BeginAnimation(TopProperty, anim_move_y);
            }
        }

        private static Point ToDip(System.Windows.Media.Matrix? fromDevice, Point devicePoint)
            => fromDevice.HasValue ? fromDevice.Value.Transform(devicePoint) : devicePoint;

        private static Point ToDevice(System.Windows.Media.Matrix? toDevice, Point dipPoint)
            => toDevice.HasValue ? toDevice.Value.Transform(dipPoint) : dipPoint;

        /// <summary>
        /// Clamp into [min,max]. When the range is inverted (the window is larger than the
        /// screen) the low bound wins, so the top/left edge stays reachable.
        /// </summary>
        private static double Clamp(double value, double min, double max)
        {
            if (max < min) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>
        /// Fade out the window. This ignores the CloseBehavior setting.
        /// </summary>
        /// <param name="closeafterfade">Set to true to close the window after. Otherwise it is only hidden.</param>
        public async Task FadeOut(bool closeafterfade = false)
        {
            if (!IsLoaded || !IsVisible || _isFadingOut) return;

            _isFadingOut = true;
            int generation = ++_fadeGeneration;
            try {
                RaiseEvent(new RoutedEventArgs(FadingOutEvent));

                //Must stay on the dispatcher thread. Task.Run(...Sleep(...)) used to
                //resume on a thread-pool thread and Hide()/Close() then threw because
                //WPF owns the window. Task.Delay captures the UI synchronization context.
                await Task.Delay(250);

                //FadeIn was called while the fade-out was in flight; keep it open.
                if (generation != _fadeGeneration) return;

                if (closeafterfade)
                {
                    CloseBehavior = CloseBehaviors.Close;
                    Close();
                }
                else Hide();
            }
            finally {
                if (generation == _fadeGeneration) _isFadingOut = false;
            }
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed) DragMove();
        }
    }
}
