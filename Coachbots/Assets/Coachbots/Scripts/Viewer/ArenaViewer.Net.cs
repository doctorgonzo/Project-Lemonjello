using Coachbots.Net;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Watching a match run on the game server (multiplayer phase 2). The server plays the match; this side keeps a
    /// mirror copy fed by its frames, and everything that draws a local match draws the mirror unchanged.
    /// For now it's a test path from the setup screen (key W, sample bots only) until the lobby arrives in phase 3.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        [Header("Multiplayer")]
        [Tooltip("The game server's WebSocket address.")]
        [SerializeField] private string serverUrl = "ws://127.0.0.1:5280/ws";

        private NetClient _net;
        private MatchMirror _mirror;
        private PlaybackClock _playClock;
        private MatchSettings _netSettings;
        private bool _netRoomRequested, _netStartRequested;
        private string _netStatus = "";
        /// <summary>Shown on the setup screen after a server match couldn't start or ended badly.</summary>
        private string _netSetupNote = "";

        private bool Online => _net != null;

        /// <summary>Sends the current setup picks to the server as a new room and starts watching it.</summary>
        private void StartOnline()
        {
            seed = new System.Random().Next(1, int.MaxValue);
            ResolvePicks(seed);
            int n = RobotCount;
            var bots = new string[n];
            for (int i = 0; i < n; i++)
            {
                BotRecord b = Library.Bots[_botPicked[i]];
                if (!b.IsSample) { _netSetupNote = "SERVER MATCHES USE SAMPLE BOTS ONLY FOR NOW"; return; }
                bots[i] = string.IsNullOrEmpty(b.BaseName) ? b.Name : b.BaseName;
            }
            _netSettings = new MatchSettings
            {
                Arena = _arenaPicked, Seed = seed, Bots = bots, Teams = _mode == ModeTeams, Drones = _droneCount,
                RadarThroughCover = _radarThroughCover, RadarMoving = _radarMoving, RadarStill = _radarStill,
            };
            string bad = MatchSetup.Validate(_netSettings);
            if (bad != null) { _netSetupNote = bad.ToUpperInvariant(); return; }

            StopOnline();
            _netSetupNote = "";
            _net = new NetClient(serverUrl, "viewer");
            _netRoomRequested = _netStartRequested = false;
            _mirror = null;
            _playClock = new PlaybackClock();
            _match = null;
            _ghosts[0] = null; _ghosts[1] = null;
            _seriesBestOf = 1;
            _cfg = MatchSetup.Config(_netSettings);
            _inSetup = false;
            _netStatus = "CONNECTING TO " + serverUrl.ToUpperInvariant();
        }

        private void StopOnline()
        {
            if (_net == null) return;
            if (_net.Connected) _net.Send(Codec.Leave());
            _net.Dispose();
            _net = null;
            _mirror = null;
        }

        private void LeaveOnline(string note)
        {
            StopOnline();
            _match = null;
            _netSetupNote = note ?? "";
            EnterSetup();
        }

        private void UpdateOnline()
        {
            Keyboard k = Keyboard.current;
            if (k != null && k.escapeKey.wasPressedThisFrame) { LeaveOnline(null); return; }

            if (_net.Connected && !_netRoomRequested) { _net.Send(Codec.CreateRoom(_netSettings)); _netRoomRequested = true; _netStatus = "CREATING A ROOM"; }
            while (_net != null && _net.TryReceive(out byte[] msg))
            {
                switch (Codec.TypeOf(msg))
                {
                    case MsgType.RoomJoined:
                    {
                        RoomInfo room = Codec.ReadRoom(Codec.Body(msg));
                        if (!_netStartRequested) { _net.Send(Codec.StartMatch()); _netStartRequested = true; }
                        _netStatus = $"ROOM {room.Id}  ·  STARTING";
                        break;
                    }
                    case MsgType.MatchStart:
                        _mirror = new MatchMirror(Codec.ReadMatchStart(Codec.Body(msg)));
                        _playClock = new PlaybackClock();
                        _cfg = _mirror.Match.Config;
                        break;
                    case MsgType.Frame:
                        if (_mirror == null) break;
                        bool first = !_mirror.HasState;
                        _mirror.Push(Codec.ReadFrame(Codec.Body(msg)));
                        if (first && _mirror.HasState)
                        {
                            _match = _mirror.Match;
                            ResetMatchVisuals();
                            _netStatus = $"WATCHING ROOM {_mirror.Start.RoomId} ON THE SERVER";
                        }
                        break;
                    case MsgType.MatchEnd:
                        _mirror?.PushEnd(Codec.ReadMatchEnd(Codec.Body(msg)));
                        break;
                    case MsgType.Error:
                        _netStatus = "SERVER: " + (Codec.ReadString(Codec.Body(msg)) ?? "").ToUpperInvariant();
                        break;
                }
            }
            if (_net == null) return;
            if (_net.Closed && (_match == null || !_match.IsOver))
            {
                _netStatus = (_net.Failure ?? "the server closed the connection").ToUpperInvariant() + "  ·  ESC BACK TO SETUP";
            }
            if (_match == null || _mirror == null) return;

            // Advance the mirror at match speed, about 100 ms behind the newest frame.
            int n = _playClock.TicksToAdvance(Time.deltaTime, _cfg.Dt, _mirror.Buffered, _mirror.EndReceived);
            for (int i = 0; i < n && _mirror.Advance(); i++) AfterStep();

            float simDt = _match.IsOver ? Time.deltaTime : Now - _lastParticleTime;
            _lastParticleTime = Now;
            if (simDt > 0f)
            {
                EmitContinuous(simDt);
                _particles.Update(simDt);
            }
        }

        /// <summary>Connection status over the arena (before the first frame, or when the link drops).</summary>
        private void DrawOnlineStatus(float w)
        {
            if (!Online) return;
            bool problem = _net.Closed && (_match == null || !_match.IsOver);
            if (_match != null && !problem)
            {
                _canvas.Text(_netStatus, new Vector2(12f, _cfg.ArenaHeight + TopStripHeight - 14f), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
                return;
            }
            Vector2 c = new Vector2(w * 0.5f, _cfg.ArenaHeight * 0.5f);
            _canvas.Text(_netStatus, c, 12f, problem ? NeonPalette.Amber : NeonPalette.Text, TextAlign.Center, 0.5f);
            _canvas.Text("ESC BACK TO SETUP", c + new Vector2(0f, -26f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
        }
    }
}
