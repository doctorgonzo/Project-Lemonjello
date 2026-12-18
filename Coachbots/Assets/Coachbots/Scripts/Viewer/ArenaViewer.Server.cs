using Coachbots.Audio;
using System;
using System.IO;
using System.Text;
using Coachbots.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Which game server to talk to (multiplayer phase 8; designer 2026-12-16). The address in use is the player's own
    /// choice if they saved one (PlayerPrefs), else the address baked into the build (a text asset in Resources written
    /// by the friend-build step), else the inspector's <c>serverUrl</c>. The PLAY ONLINE screens show it with a CHANGE
    /// SERVER box. Sign-in sessions are kept per server.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        /// <summary>Resources name of the text asset holding a build's default server address (Editor/FriendBuild.cs writes it).</summary>
        public const string BakedServerResource = "ServerAddress";
        private const string ServerPrefKey = "Coachbots.ServerAddress";
        private const int MaxServerChars = 80;

        private string _serverBase, _serverDefault;
        private bool _serverEditOpen;
        private string _serverEditMsg = "";
        private readonly StringBuilder _serverEdit = new StringBuilder();

        /// <summary>The server's web address, tidy: https://play.example.com or http://localhost:5280.</summary>
        private string ServerBase => _serverBase ??= ResolveServer();

        /// <summary>The address used when the player hasn't chosen one: baked into the build, else the inspector's.</summary>
        private string ServerDefault
        {
            get
            {
                if (_serverDefault != null) return _serverDefault;
                TextAsset baked = Resources.Load<TextAsset>(BakedServerResource);
                // The first line; a second one is the build's version, for game updates.
                if (baked != null && NetClient.TryHttpBase(baked.text.Split('\n')[0].Trim(), out string b)) return _serverDefault = b;
                return _serverDefault = NetClient.TryHttpBase(serverUrl, out string i) ? i : "http://localhost:5280";
            }
        }

        private string ResolveServer() =>
            NetClient.TryHttpBase(PlayerPrefs.GetString(ServerPrefKey, ""), out string mine) ? mine : ServerDefault;

        /// <summary>The address as shown on screen (the stroke font is uppercase only).</summary>
        private string ServerLabel => ServerBase.ToUpperInvariant();

        /// <summary>"" for the inspector's own server (the file it always had), else a tag that keeps each server's session apart.</summary>
        private string ServerSessionTag
        {
            get
            {
                if (NetClient.TryHttpBase(serverUrl, out string inspector) && inspector == ServerBase) return "";
                var sb = new StringBuilder("-");
                foreach (char ch in ServerBase) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
                return sb.ToString();
            }
        }

        // ============================================================ the CHANGE SERVER box

        /// <summary>The way to another server, top right of the sign-in and room-list screens.</summary>
        private void DrawServerBar(float x, bool enabled) =>
            NetButton(new Rect(x, _cfg.ArenaHeight - 60f, 56f, 42f), null, NeonPalette.Text, enabled, OpenServerEdit, false, 13f, Icon.Server, $"SERVER: {ServerLabel}\nCLICK TO CHANGE IT");

        private void OpenServerEdit()
        {
            _serverEditOpen = true;
            _serverEditMsg = "";
            _serverEdit.Length = 0;
            _serverEdit.Append(ServerBase);
        }

        private void CloseServerEdit()
        {
            _serverEditOpen = false;
            _serverEditMsg = "";
        }

        /// <summary>Typing in the CHANGE SERVER box: letters, digits and . : / - _ only.</summary>
        private bool ServerEditTextInput(char ch)
        {
            if (!_serverEditOpen) return false;
            if (ch == '\b') { if (_serverEdit.Length > 0) _serverEdit.Length--; _serverEditMsg = ""; return true; }
            if (!ServerCharAllowed(ch) || _serverEdit.Length >= MaxServerChars) return true;
            _serverEdit.Append(char.ToLowerInvariant(ch));
            _serverEditMsg = "";
            return true;
        }

        private static bool ServerCharAllowed(char ch) =>
            (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '.' || ch == ':' || ch == '/' || ch == '-' || ch == '_';

        private void UpdateServerEdit()
        {
            Keyboard k = Keyboard.current;
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame) { CloseServerEdit(); return; }
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) { SaveServerEdit(); return; }
                // Ctrl+V: an address is usually pasted from a message.
                if ((k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed) && k.vKey.wasPressedThisFrame)
                {
                    foreach (char ch in (GUIUtility.systemCopyBuffer ?? "").Trim())
                        if (ServerCharAllowed(ch) && _serverEdit.Length < MaxServerChars) _serverEdit.Append(char.ToLowerInvariant(ch));
                    _serverEditMsg = "";
                }
            }
            ClickNetHits();
        }

        private void SaveServerEdit()
        {
            string typed = _serverEdit.ToString().Trim();
            if (typed.Length == 0) { ResetServer(); return; }
            if (!NetClient.TryHttpBase(typed, out string address)) { _serverEditMsg = "THAT ISN'T A SERVER ADDRESS  ·  TRY SOMETHING LIKE PLAY.EXAMPLE.COM"; Sfx(SfxId.Error); return; }
            UseServer(address);
        }

        private void ResetServer() => UseServer(null);

        /// <summary>Saves the player's choice (null: back to the default), drops the old server's connection and goes online again.</summary>
        private void UseServer(string address)
        {
            if (address == null || address == ServerDefault) PlayerPrefs.DeleteKey(ServerPrefKey);
            else PlayerPrefs.SetString(ServerPrefKey, address);
            PlayerPrefs.Save();
            CloseServerEdit();
            StopOnline();
            CloseSignIn();
            // Sessions are kept per server, so the old server's sign-in stays in its own file and this one starts with its own.
            _sessionToken = null;
            _serverBase = null;
            _devName.Length = 0;
            PlayOnline();
        }

        private void DrawServerEdit()
        {
            _netHits.Clear();
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            Vector2 c = new Vector2(w * 0.5f, h * 0.5f);
            ScreenIcon(Icon.Server);

            Rect box = new Rect(c.x - 520f, c.y + 60f, 1040f, 54f);
            _canvas.FillRect(box.min, box.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.8f));
            _canvas.Rect(box.min, box.max, 1.4f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.8f), 0.4f);
            bool caret = (int)(Time.unscaledTime * 2f) % 2 == 0;
            _canvas.Text(_serverEdit.ToString().ToUpperInvariant() + (caret ? "_" : ""), new Vector2(box.xMin + 14f, box.center.y - 7f), 14f, NeonPalette.Bright, TextAlign.Left, 0.4f);
            if (_serverEdit.Length > MaxServerChars * 4 / 5) _canvas.Text($"{_serverEdit.Length}/{MaxServerChars}", new Vector2(box.xMax - 8f, box.yMin - 16f), 7f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            Tip(box, "THE ADDRESS YOUR HOST GAVE YOU. CTRL+V PASTES");
            if (_serverEditMsg.Length > 0) _canvas.Text(_serverEditMsg, new Vector2(c.x, box.yMin - 34f), 11f, NeonPalette.Amber, TextAlign.Center, 0.4f);

            bool onDefault = ServerBase == ServerDefault;
            NetButton(new Rect(c.x - 235f, c.y - 80f, 320f, 54f), "CONNECT", NeonPalette.Bright, true, SaveServerEdit, true, 13f, Icon.Check, "ENTER");
            NetButton(new Rect(c.x + 95f, c.y - 80f, 140f, 54f), null, NeonPalette.Amber, !onDefault, ResetServer, false, 13f, Icon.Retry,
                onDefault ? "YOU'RE ON THE USUAL SERVER" : $"BACK TO THE USUAL SERVER: {ServerDefault.ToUpperInvariant()}");
            BackButton(_netHits, "BACK  ·  ESC", CloseServerEdit);
        }

        // ============================================================ saved session

        /// <summary>
        /// The session token lives in the project's Library folder in the editor and in the player's data folder in builds,
        /// never in Assets (that is in the repo). One file per server: a token only means something to the server that
        /// gave it. Multiplayer Play Mode's extra players share the main editor's Library, so each gets its own file from
        /// the -name it's launched with ("Player 2" ...) and signs in as someone different.
        /// </summary>
        private string SessionFile => Application.isEditor
            ? Path.Combine(Application.dataPath, "..", "Library", "CoachbotsSession" + EditorPlayerSuffix + ServerSessionTag + ".txt")
            : Path.Combine(Application.persistentDataPath, "session" + ServerSessionTag + ".txt");

        /// <summary>"" in the main editor; "-Player2" and so on in a Multiplayer Play Mode player.</summary>
        private static string EditorPlayerSuffix
        {
            get
            {
                string[] args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-name");
                if (i < 0 || i + 1 >= args.Length) return "";
                var sb = new StringBuilder("-");
                foreach (char ch in args[i + 1]) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                return sb.Length > 1 ? sb.ToString() : "";
            }
        }

        private (string token, string name) LoadSession()
        {
            try
            {
                string file = SessionFile;
                if (!File.Exists(file)) return (null, null);
                string[] lines = File.ReadAllLines(file);
                return lines.Length >= 1 && lines[0].Length > 0 ? (lines[0], lines.Length > 1 ? lines[1] : "") : (null, null);
            }
            catch (Exception) { return (null, null); }
        }

        private void SaveSession(string token, string name)
        {
            try
            {
                string file = SessionFile;
                if (token == null) { if (File.Exists(file)) File.Delete(file); return; }
                File.WriteAllLines(file, new[] { token, name ?? "" });
            }
            catch (Exception e) { Debug.LogWarning("Couldn't save the sign-in session: " + e.Message); }
        }
    }
}
