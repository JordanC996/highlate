using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Highlate
{
    // The user's choices, in settings.json of the data folder. The keys and the ChatGPT sign-in are
    // encrypted by Windows for this user of this computer: the file is of no use anywhere else.
    // Read and written by the window's thread and by the ones that talk to an AI.
    class Settings
    {
        public bool Welcomed { get; set; }      // the first window has been closed
        public bool On { get; set; }            // as it was left
        public bool Always { get; set; }        // every selection goes to the AI
        public string Ai { get; set; }          // id of the service in use; empty: only this computer's translation
        public string Host { get; set; }        // this installation, for the ChatGPT sign-in: a random number
        public Dictionary<string, string> Models { get; set; }
        public Dictionary<string, string> Secrets { get; set; }

        static readonly object gate = new object();
        static Settings current;

        public Settings()
        {
            On = true;
            Ai = "";
            Models = new Dictionary<string, string>();
            Secrets = new Dictionary<string, string>();
        }

        static string Place { get { return Path.Combine(Program.Data, "settings.json"); } }

        public static Settings Current
        {
            get { lock (gate) return current ?? (current = Read()); }
        }

        static Settings Read()
        {
            try { return new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(Place, Encoding.UTF8)) ?? new Settings(); }
            catch (IOException) { }                   // the first time there is none
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }             // damaged: better to start again than not to start
            catch (InvalidOperationException) { }
            return new Settings();
        }

        // Written aside and then moved over, so that a power cut leaves the old file or the new one.
        public void Save()
        {
            lock (gate)
            {
                Directory.CreateDirectory(Program.Data);
                string aside = Place + ".nuovo";
                File.WriteAllText(aside, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(Place)) File.Replace(aside, Place, null);
                else File.Move(aside, Place);
            }
        }

        public string Model(string service)
        {
            string model;
            lock (gate) return Models.TryGetValue(service, out model) ? model : null;
        }

        public void SetModel(string service, string model) { lock (gate) Models[service] = model; }

        // Null when there is none, or when it was encrypted by another user or computer.
        public string Secret(string service)
        {
            string hidden;
            lock (gate) if (!Secrets.TryGetValue(service, out hidden)) return null;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(hidden), null, DataProtectionScope.CurrentUser)); }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }

        public void SetSecret(string service, string value)
        {
            string hidden = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
            lock (gate) Secrets[service] = hidden;
        }
    }

    static class Autostart
    {
        // What Windows starts, word for word: the tests put it back as they found it.
        public static string Command
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key)) return k == null ? null : k.GetValue(Program.Name) as string; }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
                    if (value == null) k.DeleteValue(Program.Name, false); else k.SetValue(Program.Name, value);
            }
        }

        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool On
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
                    return k != null && k.GetValue(Program.Name) != null;
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (value) k.SetValue(Program.Name, "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue(Program.Name, false);
                }
            }
        }
    }
}
