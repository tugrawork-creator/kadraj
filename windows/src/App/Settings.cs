using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using Kadraj.Capture;
using Kadraj.Interop;
using Kadraj.Models;
using Kadraj.Shots;

namespace Kadraj.App
{
    /// <summary>
    /// What Kadraj remembers about itself, in %APPDATA%\Kadraj\settings.json. Thread of the interface.
    /// </summary>
    sealed class Settings : Model
    {
        // The recorder
        public string CameraId = "", CameraName = "", MicrophoneId = "", MicrophoneName = "";
        /// <summary>Which ones they were before they were switched off: two can have the same name.</summary>
        public string LastCamera = "", LastMicrophone = "";
        /// <summary>Who stood in for the camera when it was switched off. Empty: it was the camera itself.</summary>
        public string LastCharacter = "";
        public bool SystemAudio = true, Countdown = true, Shortcuts;
        /// <summary>With the sound of the computer comes what is played on its other outputs, see OtherOutputs.</summary>
        public bool OtherOutputs = true;
        /// <summary>What each program plays is also recorded by itself.</summary>
        public bool SeparateSounds = true;
        public int Fps = 60;
        /// <summary>Who stands in for the camera in new recordings, as Cast.Write says it; empty: nobody. The camera keeps its settings.</summary>
        public string Character = "";
        /// <summary>The last recording was one of the camera alone.</summary>
        public bool CameraOnly;
        /// <summary>Screens and windows are recorded as games are, see RecordingOptions.</summary>
        public bool Game;
        /// <summary>Of a game only the last seconds are kept, until the user wants to have them; and how many.</summary>
        public bool Replay;
        public int ReplayLength = 30;
        /// <summary>A shout makes a clip of them as well. How loud the user speaks into which microphone is known from the last time (VoiceLevel).</summary>
        public bool Reactions;
        /// <summary>Such a clip goes to the clipboard at once, small enough for Discord (ChatLimit).</summary>
        public bool CopyClips;
        /// <summary>A short knock tells that a clip is saved and can be played. When something is wrong there are always two.</summary>
        public bool ClipSound;
        public string VoiceMicrophone = "";
        public double VoiceUsual, VoiceLoud, VoiceHeard;
        /// <summary>Tells "nothing chosen yet" (false) from "deliberately off" (true): both look like an empty id.</summary>
        public bool DidPickDefaults;
        /// <summary>A recording of the screen is streamed as well, to LiveService (see LiveServices). The keys are not here.</summary>
        public bool Live;
        public string LiveService = "twitch";
        /// <summary>To these it goes at the same time, as soon as their address and key are known.</summary>
        public List<string> LiveAlso = new List<string>();
        /// <summary>The addresses the user pasted; Twitch has one for everybody.</summary>
        public string LiveYouTube = "", LiveKick = "", LiveOther = "";
        /// <summary>The chat of the user's channel on Twitch stands over the game while it is streamed there: in this corner, and these may ask for clips (ChatOptions).</summary>
        public bool Chat;
        public string ChatChannel = "", ChatClips = "trusted";
        public int ChatCorner;
        /// <summary>The stream zooms in where the user clicks.</summary>
        public bool LiveZoom = true;
        /// <summary>The camera in the stream comes forward for whoever speaks and goes back when something happens (LiveDirector).</summary>
        public bool LiveDirector;
        /// <summary>Who edits when the user asks for it (Assistant.Way), and which model of theirs. The keys are not here.</summary>
        public string Assistant = "", AssistantPlan = "", AssistantOpenAi = "", AssistantClaude = "";
        /// <summary>The models that their ChatGPT plan includes: an id, a tab and a name in each line.</summary>
        public string AssistantPlanModels = "";
        /// <summary>The user knows that it goes on the account of their ChatGPT plan.</summary>
        public bool KnowsPlan;
        /// <summary>The viewers see only what the user has allowed (StreamShield): these programs, or everything but private texts.</summary>
        public bool Shield, ShieldShowsAll;
        /// <summary>In what may be seen, private texts are covered nevertheless.</summary>
        public bool ShieldTexts = true;
        public List<ShownProgram> ShieldPrograms = new List<ShownProgram>();
        /// <summary>Viewers do not hear these programs; the recording does.</summary>
        public List<ShownProgram> LiveQuiet = new List<ShownProgram>();
        /// <summary>Whoever records a game and has another display finds the desk of the stream there. Off once it was closed there.</summary>
        public bool LiveDesk = true;

        /// <summary>One that a stream may show: see Programs.KeyOf. The name is for the list, also when nobody knows where the program lies.</summary>
        public sealed class ShownProgram : Model
        {
            public string Key = "", Name = "";
        }

        /// <summary>Remembers whether streams may show a program.</summary>
        public void LetStreamsShow(string key, string name, bool isShown)
        {
            ShieldPrograms.RemoveAll(delegate(ShownProgram p) { return p.Key == key; });
            if (isShown) ShieldPrograms.Add(new ShownProgram { Key = key, Name = name });
            Save();
        }

        /// <summary>Remembers whether streams may have the sound of a program. The empty key is all of them, see LiveSounds.Everything: "on" lets everybody be heard again.</summary>
        public void LetStreamsHear(string key, string name, bool isHeard)
        {
            LiveQuiet.RemoveAll(delegate(ShownProgram p) { return p.Key == key || isHeard && key.Length == 0; });
            if (!isHeard && key.Length > 0) LiveQuiet.Add(new ShownProgram { Key = key, Name = name });
            Save();
        }

        // Export
        /// <summary>Where the last file went.</summary>
        public string ExportFolder = "";
        /// <summary>What it was like; new recordings begin with it. Never changed in place: recordings end on other threads.</summary>
        public ExportSettings LastExport = new ExportSettings();
        /// <summary>How many megabytes a video may have that is copied for a chat. Discord takes 20 from everybody (since August 2026).</summary>
        public int ChatLimit = 20;

        /// <summary>The shortcut for screenshots, one of HotKeys.ShotChoices</summary>
        public string ShotKey = "";
        /// <summary>What the last one was drawn on with, and what it lay on</summary>
        public ShotHabits ShotHabits = new ShotHabits();

        // Speech
        /// <summary>"tr" ...; empty: nothing chosen yet. Kadraj 2 also knew "auto" and languages that are not there any more.</summary>
        public string SpeechLanguage = "";
        /// <summary>The look of the subtitles that clips get when Kadraj makes them by itself, see SubtitleDesign.Key</summary>
        public string ClipLook = "";

        // Updates
        public bool AutomaticUpdates = true;
        public Timestamp? LastCheck, DismissedAt;
        public string LatestVersion = "", DismissedVersion = "";

        /// <summary>The user knows that Kadraj goes on running when its windows are closed.</summary>
        public bool ToldAboutTray;
        /// <summary>The user was asked whether to install Kadraj, and would rather not.</summary>
        public bool UsedWithoutSetup;

        /// <summary>Where a window was: "library", "left top width height" or "... max"</summary>
        public sealed class WindowPlace : Model
        {
            public string Name = "", Place = "";
        }

        public List<WindowPlace> Places = new List<WindowPlace>();

        static Settings shared;

        public static Settings Shared
        {
            get { return shared ?? (shared = Load()); }
        }

        public static string FileName
        {
            get
            {
                string file = Environment.GetEnvironmentVariable("KADRAJ_SETTINGS");
                return !string.IsNullOrEmpty(file) ? file
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kadraj", "settings.json");
            }
        }

        /// <summary>As they are on the disk now.</summary>
        public static Settings Load()
        {
            try
            {
                if (File.Exists(FileName)) return Read(File.ReadAllText(FileName));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            return new Settings();
        }

        /// <summary>
        /// Up to 2.7 nothing was streamed while only the last seconds of a game were kept, even if the stream was still switched on.
        /// Now both go together: whoever left it on back then would suddenly be on air. They switch it on again themselves.
        /// A display or a window was streamed all the same, whatever had been chosen for games: there the stream stays on.
        /// </summary>
        public static Settings Read(string text)
        {
            object stored = Json.Parse(text);
            Settings s = Json.To<Settings>(stored) ?? new Settings();
            Dictionary<string, object> values = stored as Dictionary<string, object>;
            if (s.Live && s.Game && s.Replay && values != null && !values.ContainsKey(Json.Key("LiveAlso"))) s.Live = false;
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FileName)));
                Files.WriteSafely(FileName, Json.Write(Json.From(this)));
            }
            catch (IOException) { }                     // then it is forgotten, nothing worse
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Nothing if it was another microphone, or none.</summary>
        public VoiceLevel VoiceIn(string microphone)
        {
            return microphone == VoiceMicrophone ? new VoiceLevel { Usual = VoiceUsual, Loud = VoiceLoud, Heard = VoiceHeard } : new VoiceLevel();
        }

        /// <summary>Only what was heard for a while says anything.</summary>
        public void KeepVoice(string microphone, VoiceLevel voice)
        {
            if (microphone == null || voice.Heard < 5) return;
            VoiceMicrophone = microphone;
            VoiceUsual = Math.Round(voice.Usual, 1);
            VoiceLoud = Math.Round(voice.Loud, 1);
            VoiceHeard = Math.Round(voice.Heard);
            Save();
        }

        // ------------------------------------------------------------------ Places of windows

        /// <summary>Puts the window where it was last time, if that place still exists, and remembers where it goes.</summary>
        public void Place(Window window, string name, double width, double height)
        {
            Rect screen = SystemParameters.WorkArea;
            window.Width = Math.Max(window.MinWidth, Math.Min(width, screen.Width - 40));
            window.Height = Math.Max(window.MinHeight, Math.Min(height, screen.Height - 40));
            WindowPlace stored = Places.Find(delegate(WindowPlace p) { return p.Name == name; });
            if (stored != null)
            {
                string[] parts = stored.Place.Split(' ');
                double l, t, w, h;
                System.Globalization.CultureInfo c = System.Globalization.CultureInfo.InvariantCulture;
                System.Globalization.NumberStyles n = System.Globalization.NumberStyles.Float;
                if (parts.Length >= 4 && double.TryParse(parts[0], n, c, out l) && double.TryParse(parts[1], n, c, out t)
                    && double.TryParse(parts[2], n, c, out w) && double.TryParse(parts[3], n, c, out h) && IsOnScreen(l, t, w))
                {
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = l;
                    window.Top = t;
                    window.Width = Math.Max(window.MinWidth, w);
                    window.Height = Math.Max(window.MinHeight, h);
                    if (parts.Length > 4) window.Loaded += delegate { window.WindowState = WindowState.Maximized; };
                }
            }
            // Two of a kind do not lie exactly on top of each other.
            if (window.WindowStartupLocation == WindowStartupLocation.Manual && !Design.KadrajWindow.IsTest)
                foreach (Window other in Application.Current.Windows)
                    if (other != window && other.IsVisible && Math.Abs(other.Left - window.Left) < 8 && Math.Abs(other.Top - window.Top) < 8)
                    {
                        window.Left += 32;
                        window.Top += 32;
                    }
            window.Closing += delegate { Remember(window, name); };
        }

        public void Remember(Window window, string name)
        {
            Rect r = window.RestoreBounds;
            if (r.IsEmpty || r.Width < 100) return;
            Places.RemoveAll(delegate(WindowPlace p) { return p.Name == name; });
            Places.Add(new WindowPlace
            {
                Name = name, Place = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} {1:0} {2:0} {3:0}", r.Left, r.Top, r.Width, r.Height)
                    + (window is Design.KadrajWindow ? ((Design.KadrajWindow)window).IsFilling ? " max" : "" : window.WindowState == WindowState.Maximized ? " max" : "")
            });
            Save();
        }

        /// <summary>One must be able to grab the title bar.</summary>
        static bool IsOnScreen(double left, double top, double width)
        {
            return left + width > SystemParameters.VirtualScreenLeft + 120 && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 120
                && top >= SystemParameters.VirtualScreenTop - 4 && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60;
        }
    }
}
