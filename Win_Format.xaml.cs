using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Linq;
using System.Xml.Linq;
using System.IO;

namespace DesktopNote
{
    public partial class Win_Format : RoundedWindow
    {
        public MainWindow MainWin;

        public RichTextBox RTB_Main
        {
            get { return (RichTextBox)GetValue(RTB_MainProperty); }
            set { SetValue(RTB_MainProperty, value); }
        }
        public static readonly DependencyProperty RTB_MainProperty =
            DependencyProperty.Register("RTB_Main", typeof(RichTextBox), typeof(Win_Format), new PropertyMetadata(null));


        public Win_Format(MainWindow mainwin)
        {
            InitializeComponent();
            UpdateTargets(mainwin);
        }

        public void UpdateTargets(MainWindow mainwin)
        {
            MainWin = mainwin;
            RTB_Main = mainwin.RTB_Main;
            ApplyFormatMode();
        }

        private void FB1_Loaded(object sender, RoutedEventArgs e)
        {
            //the stock template keeps an 18px inner margin; a compact palette needs less
            var presenter = Template.FindName("WindowContent", this) as ContentPresenter;
            if (presenter != null) presenter.Margin = new Thickness(14, 10, 14, 12);

            //remove the inner margin of the color swatches so they fill their slot
            FlattenColorPicker(CP_Paper);
            FlattenColorPicker(CP_Font);
            FlattenColorPicker(CP_Back);
        }

        /// <summary>
        /// Trims the padding of the color picker toggle button. The template part is only
        /// available after the picker's own template has been applied, so everything here
        /// is optional and must never throw (this runs inside the Loaded event).
        /// </summary>
        private static void FlattenColorPicker(ContentControl host)
        {
            try {
                var cp = host?.Content as Xceed.Wpf.Toolkit.ColorPicker;
                if (cp == null) return;
                cp.ApplyTemplate();
                if (cp.Template == null) return;

                var toggle = cp.Template.FindName("PART_ColorPickerToggleButton", cp) as ContentControl;
                var grid = toggle?.Content as Grid;
                if (grid != null) grid.Margin = new Thickness(0);
            }
            catch (Exception ex) {
                System.Diagnostics.Debug.Print("color picker layout: " + ex.Message);
            }
        }

        private void FB1_FadingIn(object sender, RoutedEventArgs e)
        {
            //initialize values
            LoadValues();
        }

        /// <summary>
        /// Manually refresh control values.
        /// </summary>
        internal void LoadValues()
        {
            WinAPI.BringToTop(this);
            ApplyFormatMode();
            //load filename
            WTB_FileName.Text = MainWin.CurrentSetting.Doc_FileName;
            //load paper color
            ((Xceed.Wpf.Toolkit.ColorPicker)CP_Paper.Content).SelectedColor = MainWin.CurrentSetting.PaperColor;

            if (MainWin.CurrentSetting.Format == Setting.NoteFormat.Markdown) return;   //markdown has no rich formatting

            if (!RTB_Main.Selection.IsEmpty) {
                //load font
                if (RTB_Main.Selection.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily caretfont)
                    App.FormatWindow.CB_Font.SelectedValue = caretfont.Source;
                else //multiple fonts
                    App.FormatWindow.CB_Font.SelectedIndex = -1;
                App.FormatWindow.CB_Font.ToolTip = (string)App.Res["tooltip_font_selection"];
                //load font color
                var fontcolorpicker = (Xceed.Wpf.Toolkit.ColorPicker)App.FormatWindow.CP_Font.Content;
                if (RTB_Main.Selection.GetPropertyValue(TextElement.ForegroundProperty) is SolidColorBrush caretfontcolor)
                    fontcolorpicker.SelectedColor = new Color?(caretfontcolor.Color);
                else fontcolorpicker.SelectedColor = null;
                //load back color
                var backcolorpicker = (Xceed.Wpf.Toolkit.ColorPicker)App.FormatWindow.CP_Back.Content;
                if (RTB_Main.Selection.GetPropertyValue(TextElement.BackgroundProperty) is SolidColorBrush caretbackcolor)
                    backcolorpicker.SelectedColor = new Color?(caretbackcolor.Color);
                else backcolorpicker.SelectedColor = null;
            }
            else {
                //load global font
                App.FormatWindow.CB_Font.SelectedValue = MainWin.CurrentSetting.Font;
                App.FormatWindow.CB_Font.ToolTip = (string)App.Res["tooltip_font_default"];
                //load global font color
                ((Xceed.Wpf.Toolkit.ColorPicker)App.FormatWindow.CP_Font.Content).SelectedColor = MainWin.CurrentSetting.FontColor;
                //load global back color
                ((Xceed.Wpf.Toolkit.ColorPicker)App.FormatWindow.CP_Back.Content).SelectedColor = MainWin.CurrentSetting.BackColor;
            }
        }

        #region Menu Events
        private void ColorChange(object sender, RoutedPropertyChangedEventArgs<Color?> e)
        {
            if (e.NewValue.HasValue && sender is Xceed.Wpf.Toolkit.ColorPicker cp && cp.IsOpen) {
                var which = ((ContentControl)cp.Parent).Name;
                //in markdown mode only the paper color makes sense
                if (MainWin.CurrentSetting.Format == Setting.NoteFormat.Markdown && which != "CP_Paper") return;
                switch (which) {
                    case "CP_Font":
                        if (!RTB_Main.Selection.IsEmpty) //only change selected
                            RTB_Main.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, new SolidColorBrush(e.NewValue.Value));
                        else //change default
                        {
                            RTB_Main.Foreground = new SolidColorBrush(e.NewValue.Value);
                            RTB_Main.CaretBrush = new SolidColorBrush(e.NewValue.Value);
                            MainWin.CurrentSetting.FontColor = e.NewValue.Value;
                        }
                        break;
                    case "CP_Back":
                        if (!RTB_Main.Selection.IsEmpty) //only change selected
                            RTB_Main.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, new SolidColorBrush(e.NewValue.Value)); //the caret color will be changed as well
                        else //change default
                        {
                            RTB_Main.Background = new SolidColorBrush(e.NewValue.Value);
                            MainWin.CurrentSetting.BackColor = e.NewValue.Value;
                        }
                        break;
                    case "CP_Paper":
                        MainWin.CurrentSetting.PaperColor = e.NewValue.Value;
                        break;
                }
            }
        }

        internal void ToggleStrike(object sender, RoutedEventArgs e)
        {
            //strike-through
            dynamic tdc = RTB_Main.Selection.GetPropertyValue(Inline.TextDecorationsProperty);
            if (tdc == DependencyProperty.UnsetValue || tdc.Count > 0)
                tdc = null;
            else
                tdc = TextDecorations.Strikethrough;
            RTB_Main.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, tdc);
        }

        internal void ToggleHighlight(object sender, RoutedEventArgs e)
        {
            if (RTB_Main.Selection.GetPropertyValue(TextElement.BackgroundProperty) is SolidColorBrush)
                RTB_Main.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, null);
            else {
                RTB_Main.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, new SolidColorBrush(Colors.Black));
                RTB_Main.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, new SolidColorBrush(Colors.Yellow));
            }
        }

        internal void IncreaseSize(object sender, RoutedEventArgs e)
        {
            if (RTB_Main.Selection.IsEmpty)
                RTB_Main.FontSize += 1;
            else {
                var img = RTB_Main.Selection.Start.GetNextContextPosition(LogicalDirection.Forward)?.GetImageElement();
                if (img != null) {
                    var startW = double.IsNaN(img.Width) ? img.ActualWidth : img.Width;
                    var startH = double.IsNaN(img.Height) ? img.ActualHeight : img.Height;
                    img.VerticalAlignment = VerticalAlignment.Bottom;
                    img.HorizontalAlignment = HorizontalAlignment.Left;
                    img.Width = startW * 1.1;
                    img.Height = startH * 1.1;
                }
                else
                    EditingCommands.IncreaseFontSize.Execute(null, RTB_Main);
            }
        }

        internal void DecreaseSize(object sender, RoutedEventArgs e)
        {
            if (RTB_Main.Selection.IsEmpty) {
                if (RTB_Main.FontSize > 1) RTB_Main.FontSize -= 1;
            }
            else {
                var img = RTB_Main.Selection.Start.GetNextContextPosition(LogicalDirection.Forward)?.GetImageElement();
                if (img != null) {
                    var startW = double.IsNaN(img.Width) ? img.ActualWidth : img.Width;
                    var startH = double.IsNaN(img.Height) ? img.ActualHeight : img.Height;
                    img.VerticalAlignment = VerticalAlignment.Bottom;
                    img.HorizontalAlignment = HorizontalAlignment.Left;
                    img.Width = startW * 0.9;
                    img.Height = startH * 0.9;
                }
                else
                    EditingCommands.DecreaseFontSize.Execute(null, RTB_Main);
            }
        }

        internal void PasteAsText(object sender, RoutedEventArgs e)
        {
            var txt = Clipboard.GetText();
            RTB_Main.CaretPosition.InsertTextInRun(txt);
            var newpos = RTB_Main.CaretPosition.GetPositionAtOffset(txt.Length);
            if (newpos != null) RTB_Main.CaretPosition = newpos;
        }

        internal void Find(object sender, RoutedEventArgs e)
        {
            FadeOut();
            var win = new Win_Search(MainWin);
            win.FadeIn();
        }

        #endregion

        #region Markdown palette
        /// <summary>
        /// Shows the rich-text palette or the markdown syntax palette depending on the note format.
        /// </summary>
        internal void ApplyFormatMode()
        {
            if (MainWin == null) return;
            var isMd = MainWin.CurrentSetting.Format == Setting.NoteFormat.Markdown;
            Grid_Rich.Visibility = isMd ? Visibility.Collapsed : Visibility.Visible;
            Grid_Md.Visibility = isMd ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string Res(string key) => App.Res[key] as string;

        private void MdBold(object sender, RoutedEventArgs e) => MainWin.MdWrapSelection("**", "**", Res("md_bold"));
        private void MdItalic(object sender, RoutedEventArgs e) => MainWin.MdWrapSelection("*", "*", Res("md_italic"));
        private void MdStrike(object sender, RoutedEventArgs e) => MainWin.MdWrapSelection("~~", "~~", Res("md_strike"));
        private void MdCode(object sender, RoutedEventArgs e) => MainWin.MdWrapSelection("`", "`", Res("md_code_ph"));
        private void MdLink(object sender, RoutedEventArgs e) => MainWin.MdWrapSelection("[", "](https://)", Res("md_link_ph"));
        private void MdHeading(object sender, RoutedEventArgs e) => MainWin.MdPrefixSelectedLines("# ");
        private void MdQuote(object sender, RoutedEventArgs e) => MainWin.MdPrefixSelectedLines("> ");
        private void MdList(object sender, RoutedEventArgs e) => MainWin.MdPrefixSelectedLines("- ");
        private void MdTask(object sender, RoutedEventArgs e) => MainWin.MdPrefixSelectedLines("- [ ] ");
        private void MdCodeBlock(object sender, RoutedEventArgs e) => MainWin.MdInsertCodeBlock();
        private void MdTable(object sender, RoutedEventArgs e)
            => MainWin.MdInsertSnippet("| " + Res("md_table_col") + " 1 | " + Res("md_table_col") + " 2 |\n| --- | --- |\n|  |  |\n");

        private void SwitchToPreview(object sender, RoutedEventArgs e)
        {
            FadeOut();
            MainWin.ShowMarkdownPreview();
        }

        private void SwitchToMarkdown(object sender, RoutedEventArgs e)
        {
            FadeOut();
            if (MainWin.CurrentSetting.Format != Setting.NoteFormat.Markdown) MainWin.ToggleFormat();
        }
        #endregion

        private void CB_Font_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (App.FormatWindow.Opacity == 1 && e.AddedItems.Count == 1) {
                var mi = (ComboBoxItem)e.AddedItems[0];

                if (!RTB_Main.Selection.IsEmpty) //only change selected
                    RTB_Main.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, mi.FontFamily);
                else //change default
                {
                    RTB_Main.FontFamily = mi.FontFamily;
                    MainWin.CurrentSetting.Font = mi.FontFamily.Source;
                }
            }
        }

        private void Button_Options_Click(object sender, RoutedEventArgs e)
        {
            FadeOut();
            new Win_Options(MainWin).FadeIn();
        }

        private void Button_NewNote_Click(object sender, RoutedEventArgs e)
        {
            Helpers.NewNote(MainWin.CurrentSetting);
            Close();
        }

        private void Button_Close_Click(object sender, RoutedEventArgs e)
        {
            switch (Helpers.MsgBox("msgbox_delete_confirm", button: MessageBoxButton.YesNoCancel, image: MessageBoxImage.Exclamation)) {
                case MessageBoxResult.Yes:
                    File.Delete(MainWin.CurrentSetting.Doc_Location);
                    File.Delete(MainWin.CurrentSetting.Bak_Location);
                    Setting.NoteList.Remove(MainWin.CurrentSetting.Doc_Location);
                    MainWin.Close(true); FadeOut(); break;
                case MessageBoxResult.No:
                    Setting.NoteList.Remove(MainWin.CurrentSetting.Doc_Location);
                    MainWin.Close(true); FadeOut(); break;
                default:
                    return;
            }

            //exit app if all windows are closed
            if (App.MainWindows.Count == 0) App.Quit();
        }

        private void Button_OpenNote_Click(object sender, RoutedEventArgs e)
        {
            var path = Helpers.OpenFileDialog(this, false, MainWin.CurrentSetting.Doc_Location);
            if (path == null) return;

            Helpers.OpenNote(path)?.Show();
            Close();
        }

        private void Button_Exit_Click(object sender, RoutedEventArgs e)
        {
            App.Quit();
        }
        
        private void WTB_FileName_TextChanged(object sender, TextChangedEventArgs e)
        {
            var dir = Path.GetDirectoryName(MainWin.CurrentSetting.Doc_Location);
            MainWin.CurrentSetting.Doc_Location = (string.IsNullOrEmpty(dir) ? dir : dir + @"\") + WTB_FileName.Text;
        }
    }
}
