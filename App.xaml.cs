using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Windows;
using System.Threading.Tasks;
using System.IO;
using System.Web.Script.Serialization;
using System.Net;
using System.Diagnostics;
using System.Reflection;

namespace DesktopNote
{
    public partial class App : Application
    {
        public static readonly string AppRootDir = AppDomain.CurrentDomain.BaseDirectory;
        public static Assembly Assembly => Assembly.GetExecutingAssembly();
        public static List<MainWindow> MainWindows = new List<MainWindow>();
        public static ResourceDictionary Res;
        public static Win_Format FormatWindow;
        public static Win_Search SearchWindow;
        public static Win_Options OptionsWindow;
        public static Win_Group GroupWindow;
        public static Rect CurrScrnRect;
        /// <summary>Set while Quit() walks the notes, so closing them does not re-layout piles.</summary>
        internal static bool Quitting;
        //internal const int MaxWindowCount = 2;//need to set this to 4 while debugging if you use live debug toolbar in vs2015.
        public const string MutexString = @"{39622D35-176E-453D-B1FD-E4EC1EAF31DC}";
        private System.Threading.Mutex mtx;
        public static Hardcodet.Wpf.TaskbarNotification.TaskbarIcon TrayIcon;

        [DllImport("shlwapi.dll")]
        private static extern bool PathIsNetworkPath(string pszPath);

        /// <summary>
        /// Crash/startup log next to the exe. Kept deliberately dumb: when the app dies silently
        /// this file is the only way to tell a real crash from the single-instance exit.
        /// </summary>
        private static string LogFile
        {
            get {
                try { return Path.Combine(AppRootDir, "DesktopNote.log"); }
                catch { return null; }
            }
        }

        internal static void Log(string message)
        {
            Debug.Print(message);
            var path = LogFile;
            if (path == null) return;
            try {
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
            }
            catch { }
        }

        internal static void LogCrash(Exception ex, string stage)
        {
            Log("[EXCEPTION] " + stage + Environment.NewLine + (ex == null ? "(null)" : ex.ToString()));
        }

        private void RunCheck(object sender1, StartupEventArgs e1)
        {
            //log everything that escapes, so a silent death can be told apart from a normal exit
            DispatcherUnhandledException += (s, e) => {
                LogCrash(e.Exception, "dispatcher");
                //a broken event handler must not take the whole note down - keep running and log it
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash(e.ExceptionObject as Exception, "appdomain");
            TaskScheduler.UnobservedTaskException += (s, e) => {
                LogCrash(e.Exception, "task");
                e.SetObserved();
            };
            Log($"start v{Assembly.GetName().Version} pid={Process.GetCurrentProcess().Id}");

            //check if app is already running
            if (SingleInstance.CheckExist(MutexString, ref mtx)) {
                Log("another instance is running - asking it to show its notes, then exit");
                SingleInstance.SendNotifyMessage(SingleInstance.HWND_BROADCAST, SingleInstance.RegisteredWM, IntPtr.Zero, IntPtr.Zero);
                Current.Shutdown();
                return;
            }

            AppDomain.CurrentDomain.AssemblyResolve += (object sender, ResolveEventArgs e) => {
                var desiredAssembly = new AssemblyName(e.Name).Name;
                switch (desiredAssembly) {
                    case "Xceed.Wpf.Toolkit":
                    case "Hardcodet.Wpf.TaskbarNotification":
                        var ressourceName = "DesktopNote.Resources." + desiredAssembly + ".dll";
                        using (var stream = Assembly.GetManifestResourceStream(ressourceName)) {
                            byte[] assemblyData = new byte[stream.Length];
                            stream.Read(assemblyData, 0, assemblyData.Length);
                            return Assembly.Load(assemblyData);
                        }
                    default:
                        return null;
                }
            };

            //localization
            var lang = System.Threading.Thread.CurrentThread.CurrentCulture.Name.Substring(0, 2);
            //check if stringresources.lang exist
            bool langadded = false;
            var resourceName = Assembly.GetName().Name + ".g";
            var resourceManager = new System.Resources.ResourceManager(resourceName, Assembly);
            try {
                var resourceSet = resourceManager.GetResourceSet(System.Threading.Thread.CurrentThread.CurrentCulture, true, true);
                foreach (System.Collections.DictionaryEntry resource in resourceSet) {
                    if ((string)resource.Key == @"resources/stringresources." + lang + ".baml") {
                        var dict = new ResourceDictionary {
                            Source = new Uri(@"Resources\StringResources." + lang + ".xaml", UriKind.Relative)
                        };
                        Resources.MergedDictionaries.Add(dict);
                        langadded = true;
                        break;
                    }
                }
            }
            finally {
                resourceManager.ReleaseAllResources();
            }
            //set english as fallback language
            if (!langadded)
                Resources.MergedDictionaries.Add(new ResourceDictionary() { Source = new Uri(@"Resources\StringResources.en.xaml", UriKind.Relative) });

            // check for updates
            Task.Run(() => {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

                var localVer = Assembly.GetName().Version;
                var req = WebRequest.CreateHttp($@"https://api.github.com/repos/changbowen/{nameof(DesktopNote)}/releases/latest");
                req.ContentType = @"application/json; charset=utf-8";
                req.UserAgent = nameof(DesktopNote); // needed otherwise 403
                req.Timeout = 10000;
                using (var res = req.GetResponse())
                using (var stream = res.GetResponseStream())
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8)) {
                    var dict = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                    if (!dict.TryGetValue("tag_name", out var tagName)) return;
                    var remoteVer = Version.Parse(((string)tagName).TrimStart('v'));
                    if (localVer < remoteVer && MessageBox.Show(string.Format((string)Res["msgbox_new_version_avail"],
                        localVer, remoteVer), string.Empty, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK) {
                        Process.Start(@"explorer", $@"https://github.com/changbowen/{nameof(DesktopNote)}/releases");
                    }
                }
            });

            //other run checks
            if (PathIsNetworkPath(AppDomain.CurrentDomain.BaseDirectory)) {
                Helpers.MsgBox("msgbox_run_from_network", button: MessageBoxButton.OK, image: MessageBoxImage.Exclamation);
                Current.Shutdown();
                return;
            }
            Res = Current.Resources;

            //migrate settings from a previous version BEFORE the note list is read.
            //Upgrade() used to run in Win_Main_Loaded, i.e. only after a window existed: with a bumped
            //assembly version the new settings folder starts empty, so no window was created, the old
            //NoteList was never merged, and quitting rewrote NoteList from the open windows only.
            Setting.Upgrade();

            //load notes
            foreach (var path in Setting.NoteList.Cast<string>().ToArray()) {
                try {
                    Helpers.OpenNote(path)?.Show();
                }
                catch (Exception ex) {
                    LogCrash(ex, "open note: " + path);
                }
            }

            Log($"{MainWindows.Count} note window(s) opened");
            if (MainWindows.Count == 0) Helpers.NewNote();

            //stacks can only be laid out once every note exists
            NoteGroups.ApplyAll();
        }

        public async static void Quit()
        {
            Quitting = true;
            //update notelist
            Setting.NoteList.Clear();
            Setting.NoteList.AddRange(MainWindows.Select(w => w.CurrentSetting.Doc_Location).ToArray());
            Setting.Save();

            foreach (var win in MainWindows.ToArray()) {
                await win.Close();
            }

            Current.Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Log($"exit, code={e.ApplicationExitCode}");
            base.OnExit(e);
            mtx?.Close();
        }
    }
}
