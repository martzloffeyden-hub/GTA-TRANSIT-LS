using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;

namespace TransitLS
{
    // TRANSIT LS : drive for LS Transit / Dashound, or ride the bus.
    // The network is the game's own: every bus shelter placed in the map (read from the ymaps) and the real LS Transit
    // depot yard. Driving: timetable, stop beside the shelter (doors on the right), open/close the doors, riders board
    // and get off where they asked, ride comfort, speed limits, pay per game hour. Riding: wait at a shelter, a real bus
    // drives to you, pay the fare, ring for your stop.
    public sealed partial class TransitScript : Script
    {
        private const string IniPath = @"scripts\TransitLS.ini";
        private const string LogPath = @"scripts\TransitLS.log";
        private const string SavePath = @"scripts\TransitLS.carriere";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string[] RiderModels =
        {
            "a_m_y_business_01", "a_f_y_business_01", "a_m_m_eastsa_01", "a_f_m_downtown_01", "a_m_y_downtown_01",
            "a_f_y_hipster_01", "a_m_y_hipster_01", "a_f_y_tourist_01", "a_m_y_latino_01", "a_f_m_bevhills_01",
            "a_m_m_soucent_01", "a_f_m_soucent_01", "a_m_y_stbla_01", "a_f_y_eastsa_01", "a_m_o_soucent_01",
            "a_f_o_soucent_01", "a_f_y_genhot_01", "a_m_y_genstreet_01", "a_f_m_eastsa_01", "a_m_m_bevhills_01"
        };
        private static readonly string[] CountryModels = { "a_m_m_salton_01", "a_f_m_salton_01" };
        private const string DriverModel = "s_m_m_gentransport";
        private const int NormalDriving = 786603;
        private readonly Random rng = new Random();

        // ---- config
        private bool enabled = true, requireSide = true, stopBlips = true, depotBlipOn = true, hudOn = true;
        private Keys actionKey = Keys.L, menuKey = Keys.Control | Keys.Alt | Keys.L;
        private float wage = 27.5f, fareUrban = 1.75f, fareCoach = 18.5f;
        private int maxWaiting = 5, maxOnboard = 12;
        private string[] busModels = { "bus", "coach", "airbus", "rentalbus", "tourbus" };

        // ---- state
        private Career career = new Career();
        private Duty duty;
        private Ride ride;
        private Blip depotBlip;
        private readonly Dictionary<int, Blip> footBlips = new Dictionary<int, Blip>();
        private readonly Dictionary<int, Geo> geos = new Dictionary<int, Geo>();
        private readonly Dictionary<string, string> lineNames = new Dictionary<string, string>();
        private readonly List<int>[] linesAt = new List<int>[Rules.Stops.Length];
        private readonly TextElement hud;
        private string hudText = "";
        private int nextFootScan, nextHudBuild, nextDepotCheck;
        private bool keyHeld, wasInBus;
        private readonly OutputArgument outP = new OutputArgument(), outH = new OutputArgument();

        private sealed class Geo
        {
            public Vector3 Shelter, Point, Away;
            public float Serve;
            public bool Road;
            public int TriedAt;
            public string Name = "";
        }

        public TransitScript()
        {
            for (int i = 0; i < linesAt.Length; i++) linesAt[i] = new List<int>();
            for (int l = 0; l < Rules.Lines.Length; l++)
                foreach (int id in Rules.Lines[l].Stops)
                    if (!linesAt[id].Contains(l)) linesAt[id].Add(l);
            LoadConfig();
            LoadCareer();
            hud = new TextElement("", new PointF(1266f, 290f), .40f, Color.FromArgb(235, 240, 240, 240), GTA.UI.Font.ChaletLondon, Alignment.Right, true, true);
            Tick += OnTick;
            KeyDown += OnKeyDown;
            KeyUp += OnKeyUp;
            Aborted += (s, e) => Shutdown();
            Log("INIT TransitLS 1.0 stops=" + Rules.Stops.Length + " lines=" + Rules.Lines.Length + " side=" + requireSide + " keys=" + KeyName(actionKey) + "/" + KeyName(menuKey));
        }

        private void LoadConfig()
        {
            try
            {
                ScriptSettings c = ScriptSettings.Load(IniPath);
                enabled = c.GetValue("General", "Enabled", true);
                requireSide = c.GetValue("General", "RequireCorrectSide", true);
                hudOn = c.GetValue("General", "Hud", true);
                actionKey = ParseKeys(c.GetValue("Keys", "Action", "L"), actionKey);
                menuKey = ParseKeys(c.GetValue("Keys", "Menu", "Control+Alt+L"), menuKey);
                wage = Rules.Clamp(c.GetValue<float>("Pay", "HourlyWage", 27.5f, Inv), 0f, 1000f);
                fareUrban = Rules.Clamp(c.GetValue<float>("Fares", "Urban", 1.75f, Inv), 0f, 1000f);
                fareCoach = Rules.Clamp(c.GetValue<float>("Fares", "Coach", 18.5f, Inv), 0f, 1000f);
                maxWaiting = Math.Max(0, Math.Min(8, c.GetValue("Passengers", "MaxWaitingPerStop", 5)));
                maxOnboard = Math.Max(0, Math.Min(15, c.GetValue("Passengers", "MaxOnBoard", 12)));
                stopBlips = c.GetValue("Map", "StopBlipsOnFoot", true);
                depotBlipOn = c.GetValue("Map", "DepotBlip", true);
                string models = c.GetValue("Vehicles", "Models", "bus,coach,airbus,rentalbus,tourbus");
                List<string> list = new List<string>();
                foreach (string m in models.Split(','))
                    if (m.Trim().Length > 0) list.Add(m.Trim().ToLowerInvariant());
                if (list.Count > 0) busModels = list.ToArray();
            }
            catch (Exception ex) { Log("CONFIG_ERROR " + ex.Message); }
        }

        private static Keys ParseKeys(string text, Keys fallback)
        {
            Keys all = Keys.None;
            foreach (string part in (text ?? "").Split('+'))
            {
                string p = part.Trim();
                if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) p = "Control";
                Keys k;
                if (p.Length == 0 || !Enum.TryParse(p, true, out k)) return fallback;
                all |= k;
            }
            return all == Keys.None ? fallback : all;
        }

        private static string KeyName(Keys k)
        {
            string s = "";
            if ((k & Keys.Control) != 0) s += "Ctrl+";
            if ((k & Keys.Alt) != 0) s += "Alt+";
            if ((k & Keys.Shift) != 0) s += "Maj+";
            return s + (k & Keys.KeyCode);
        }

        // =================================================================== tick and keys
        private void OnTick(object sender, EventArgs e)
        {
            if (!enabled) return;
            Ped me = Game.Player.Character;
            if (me == null || !me.Exists()) return;
            int now = Game.GameTime;
            try
            {
                DepotBlip(now);
                if (duty != null) DutyTick(me, now);
                else if (ride != null) RideTick(me, now);
                else IdleTick(me);
                FootBlips(me, now);
                DrawHud(now);
            }
            catch (Exception ex)
            {
                Log("TICK_ERROR " + ex.GetType().Name + " " + ex.Message + " @ " + ex.StackTrace);
                // A failing service is closed cleanly (riders released, the time worked paid) so nothing stays frozen.
                try { if (duty != null) EndShift("mod error (see TransitLS.log)", false); }
                catch (Exception ex2) { Log("END_ERROR " + ex2.Message); duty = null; }
                try { if (ride != null) EndRide(); }
                catch (Exception ex3) { Log("RIDE_END_ERROR " + ex3.Message); ride = null; }
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (!enabled || (e.KeyData != actionKey && e.KeyData != menuKey)) return;
            if (keyHeld) return;   // auto-repeat must not toggle the doors twice
            keyHeld = true;
            Ped me = Game.Player.Character;
            if (me == null || !me.Exists() || me.IsDead) return;
            int now = Game.GameTime;
            try
            {
                if (e.KeyData == menuKey) MenuKey(me, now);
                else ActionKey(me, now);
            }
            catch (Exception ex) { Log("KEY_ERROR " + ex.GetType().Name + " " + ex.Message + " @ " + ex.StackTrace); }
        }

        private void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == (actionKey & Keys.KeyCode) || e.KeyCode == (menuKey & Keys.KeyCode)) keyHeld = false;
        }

        private void MenuKey(Ped me, int now)
        {
            if (Blocked(me)) return;
            if (duty != null) { DutyMenu(now); return; }
            if (ride != null) { RideMenu(me, now); return; }
            Vehicle v = me.CurrentVehicle;
            if (v != null && v.Exists() && Same(v.Driver, me) && IsBus(v)) { StartDuty(v, PreferredLine(v, -1), now); return; }
            ShowCareer(me);
        }

        private void ActionKey(Ped me, int now)
        {
            if (Blocked(me)) return;
            if (duty != null)
            {
                if (me.IsInVehicle(duty.Bus) && Same(duty.Bus.Driver, me)) ToggleDoors(now);
                return;
            }
            if (ride != null) { RideAction(me, now); return; }
            if (me.IsInVehicle()) return;
            int id = NearestServed(me.Position, 9f);
            if (id >= 0) StartWaiting(me, id, now);
        }

        private void IdleTick(Ped me)
        {
            if (Blocked(me)) return;
            Vehicle v = me.CurrentVehicle;
            bool inBus = v != null && v.Exists() && Same(v.Driver, me) && IsBus(v);
            if (inBus && !wasInBus)
                GTA.UI.Screen.ShowHelpText("~y~LS Transit~s~ : " + KeyName(menuKey) + " to start your shift on a line (press again to change line).", 9000, false, false);
            wasInBus = inBus;
            if (v != null) return;
            int id = NearestServed(me.Position, 9f);
            if (id >= 0) GTA.UI.Screen.ShowHelpTextThisFrame(KeyName(actionKey) + " : wait for the bus (" + LinesLabel(id) + ")", false);
        }

        private static bool Blocked(Ped me)
        {
            if (me.IsDead || Game.IsMissionActive) return true;
            return Function.Call<bool>(Hash.IS_CUTSCENE_ACTIVE) || Function.Call<bool>(Hash.IS_PLAYER_SWITCH_IN_PROGRESS);
        }

        private bool IsBus(Vehicle v)
        {
            int h = v.Model.Hash;
            foreach (string m in busModels)
                if (new Model(m).Hash == h) return true;
            return false;
        }

        private static bool IsCoach(Vehicle v) { return v.Model.Hash == new Model("coach").Hash; }

        // Next line in the cycle; the first press picks a line that suits the vehicle (coach -> Dashound).
        private int PreferredLine(Vehicle v, int after)
        {
            int n = Rules.Lines.Length;
            if (after < 0)
            {
                bool coach = IsCoach(v);
                for (int i = 0; i < n; i++) if (Rules.Lines[i].Intercity == coach) return i;
                return 0;
            }
            return (after + 1) % n;
        }

        // =================================================================== network on the ground
        private Geo GeoOf(StopDef s, Vector3 viewer)
        {
            Geo g;
            bool near = Flat(viewer, new Vector3(s.X, s.Y, s.Z)) <= 400f;
            int now = Game.GameTime;
            // Near but no road node yet (still streaming): retry every 2 s, not every frame.
            if (geos.TryGetValue(s.Id, out g) && (g.Road || !near || now - g.TriedAt < 2000)) return g;
            g = Compute(s, near);
            g.TriedAt = now;
            geos[s.Id] = g;
            return g;
        }

        // Where the bus must stand for a shelter: the road node beside it gives the street direction; the served way is
        // the one that keeps the shelter on the right (doors side). Far away (road nodes not loaded) the shelter's own
        // orientation is used until the bus gets within 400 m.
        private Geo Compute(StopDef s, bool tryRoad)
        {
            Vector3 sh = new Vector3(s.X, s.Y, s.Z);
            Geo g = new Geo { Shelter = sh };
            string cross;
            string street = World.GetStreetName(sh, out cross);
            if (s.Terminal)
            {
                g.Point = sh; g.Serve = 0f; g.Road = true;
                g.Name = "LS Transit depot" + (string.IsNullOrEmpty(street) ? "" : " (" + street + ")");
                return g;
            }
            g.Name = string.IsNullOrEmpty(street) ? "Stop " + s.Id : street + (string.IsNullOrEmpty(cross) || cross == street ? "" : " / " + cross);
            float ax, ay;
            Rules.Dir(s.Heading, out ax, out ay);
            Vector3 away = new Vector3(ax, ay, 0f);   // shelter +Y points away from the road
            float serve = Rules.OfflineServe(s);
            if (tryRoad)
            {
                Vector3 guess = sh - away * 5f;
                if (Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, guess.X, guess.Y, guess.Z, outP, outH, 1, 3f, 0))
                {
                    Vector3 node = outP.GetResult<Vector3>();
                    float nh = outH.GetResult<float>();
                    float tx, ty;
                    Rules.Dir(nh, out tx, out ty);
                    float rx = sh.X - node.X, ry = sh.Y - node.Y;
                    float along = rx * tx + ry * ty;
                    float px = rx - along * tx, py = ry - along * ty;   // road -> shelter, square to the street
                    float lat = (float)Math.Sqrt(px * px + py * py);
                    if (lat > 1.5f && lat < 30f && Flat(node, sh) < 60f)
                    {
                        if (px * ty - py * tx < 0f) nh += 180f;   // keep the shelter on the right of the travel way
                        float offline = serve;
                        serve = Rules.Norm(nh);
                        away = new Vector3(px / lat, py / lat, 0f);
                        g.Road = true;
                        Log("GEO " + s.Id + " " + g.Name + " serve=" + serve.ToString("0", Inv) + " offline=" + offline.ToString("0", Inv) +
                            " diff=" + Rules.AngleDiff(serve, offline).ToString("0", Inv) + " lat=" + lat.ToString("0.0", Inv) + " prop=" + PropThere(s));
                    }
                }
            }
            g.Serve = serve;
            g.Away = away;
            float fx, fy;
            Rules.Dir(serve, out fx, out fy);
            // Bus origin target: curb lane (about 4 m from the shelter, toward the road), front door level with the shelter.
            g.Point = OnGround(sh - away * 4.2f - new Vector3(fx, fy, 0f) * 4f);
            return g;
        }

        // Diagnostic for the log: is the shelter really standing there in this game install?
        private static bool PropThere(StopDef s)
        {
            Prop[] p = World.GetNearbyProps(new Vector3(s.X, s.Y, s.Z), 3f, new Model(s.Model));
            return p != null && p.Length > 0;
        }

        private int NearestServed(Vector3 pos, float radius)
        {
            int best = -1;
            float bd = radius;
            for (int i = 0; i < Rules.Stops.Length; i++)
            {
                if (linesAt[i].Count == 0) continue;
                StopDef s = Rules.Stops[i];
                float d = Flat(pos, new Vector3(s.X, s.Y, s.Z));
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        private string LinesLabel(int stopId)
        {
            List<string> codes = new List<string>();
            foreach (int l in linesAt[stopId]) codes.Add(Rules.Lines[l].Intercity ? "Dashound coach " + Rules.Lines[l].Code : "line " + Rules.Lines[l].Code);
            return string.Join(", ", codes.ToArray());
        }

        private string LineName(LineDef line)
        {
            string name;
            if (lineNames.TryGetValue(line.Code, out name)) return name;
            StopDef first = Rules.Stops[line.Stops[0]], far = first;
            float fd = 0f;
            foreach (int id in line.Stops)
            {
                StopDef s = Rules.Stops[id];
                float d = Flat(new Vector3(s.X, s.Y, 0f), new Vector3(first.X, first.Y, 0f));
                if (d > fd) { fd = d; far = s; }
            }
            string a = World.GetZoneLocalizedName(new Vector3(first.X, first.Y, first.Z));
            string b = World.GetZoneLocalizedName(new Vector3(far.X, far.Y, far.Z));
            name = (line.Intercity ? "Dashound " : "Line ") + line.Code + " (" + a + (b == a ? "" : " - " + b) + ")";
            lineNames[line.Code] = name;
            return name;
        }

        // =================================================================== map
        private void DepotBlip(int now)
        {
            if (!depotBlipOn || now < nextDepotCheck) return;
            nextDepotCheck = now + 5000;
            if (depotBlip != null && depotBlip.Exists()) return;
            StopDef d = Rules.Stops[Rules.DepotId];
            depotBlip = Blip.Create(new Vector3(d.X, d.Y, d.Z));
            depotBlip.Sprite = BlipSprite.Bus;
            depotBlip.IsShortRange = true;
            depotBlip.Name = "LS Transit depot (service buses)";
        }

        private void FootBlips(Ped me, int now)
        {
            if (now < nextFootScan) return;
            nextFootScan = now + 2000;
            bool show = stopBlips && duty == null && !me.IsInVehicle();
            for (int i = 0; i < Rules.Stops.Length; i++)
            {
                if (linesAt[i].Count == 0 || i == Rules.DepotId) continue;
                StopDef s = Rules.Stops[i];
                Vector3 p = new Vector3(s.X, s.Y, s.Z);
                bool want = show && Flat(me.Position, p) < 350f;
                Blip b;
                bool has = footBlips.TryGetValue(i, out b);
                if (want && !has)
                {
                    b = Blip.Create(p);
                    b.Sprite = BlipSprite.Bus;
                    b.Scale = .6f;
                    b.IsShortRange = true;
                    b.Name = "Bus stop (" + LinesLabel(i) + ")";
                    footBlips[i] = b;
                }
                else if (!want && has)
                {
                    if (b != null && b.Exists()) b.Delete();
                    footBlips.Remove(i);
                }
            }
        }

        private void ClearFootBlips()
        {
            foreach (Blip b in footBlips.Values) if (b != null && b.Exists()) b.Delete();
            footBlips.Clear();
        }

        // =================================================================== HUD and messages
        private void DrawHud(int now)
        {
            if (!hudOn) return;
            if (now >= nextHudBuild)
            {
                nextHudBuild = now + 250;
                hudText = duty != null ? DutyHud(now) : (ride != null ? RideHud(now) : "");
            }
            if (hudText.Length == 0) return;
            hud.Caption = hudText;
            hud.Draw();
        }

        private static void Notify(string text) { GTA.UI.Notification.PostTicker(text, false, false); }

        private static void Say(string text) { GTA.UI.Screen.ShowSubtitle(text, 4500); }

        private static void Prompt(string text) { GTA.UI.Screen.ShowHelpTextThisFrame(text, false); }

        private static void Bell() { Function.Call(Hash.PLAY_SOUND_FRONTEND, -1, "CHECKPOINT_NORMAL", "HUD_MINI_GAME_SOUNDSET", false); }

        private static void Speak(Ped p, string line)
        {
            if (p != null && p.Exists() && !p.IsDead) Function.Call(Hash.PLAY_PED_AMBIENT_SPEECH_NATIVE, p, line, "SPEECH_PARAMS_FORCE_NORMAL", 0);
        }

        private void ShowCareer(Ped me)
        {
            int id = NearestServed(me.Position, 100000f);
            string near = "";
            if (id >= 0)
            {
                StopDef s = Rules.Stops[id];
                near = " Nearest stop: " + GeoOf(s, me.Position).Name + " a " + (int)Flat(me.Position, new Vector3(s.X, s.Y, s.Z)) + " m (" + LinesLabel(id) + ").";
            }
            double avg = career.Rated > 0 ? career.StarsSum / (double)career.Rated : 0;
            Notify("~y~LS Transit~s~ - " + career.Shifts + " shifts, " + career.Runs + " runs, " + career.Passengers + " riders, " +
                   career.Km.ToString("0", Inv) + " km, " + career.Earned + " $ earned" + (career.Rated > 0 ? ", rating " + avg.ToString("0.0", Inv) + "/5" : "") +
                   ", " + career.Rides + " rides as a passenger." + near);
        }

        // =================================================================== clock
        private static int MsPerMinute()
        {
            int ms = Function.Call<int>(Hash.GET_MILLISECONDS_PER_GAME_MINUTE);
            return ms > 0 ? ms : 2000;
        }

        private static int Hour() { return Function.Call<int>(Hash.GET_CLOCK_HOURS); }

        private static int MinuteOfDay() { return Hour() * 60 + Function.Call<int>(Hash.GET_CLOCK_MINUTES); }

        private static string GameTimeIn(int gameMinutes)
        {
            int m = (MinuteOfDay() + Math.Max(0, gameMinutes)) % 1440;
            return (m / 60).ToString("00", Inv) + ":" + (m % 60).ToString("00", Inv);
        }

        // =================================================================== spawning (everything we create is ours to release)
        private Ped SpawnPed(string model, Vector3 pos, float heading)
        {
            Model m = new Model(model);
            if (!m.IsInCdImage || !m.Request(1000)) { m.MarkAsNoLongerNeeded(); return null; }
            Ped p = Ped.Create(m, pos, heading);
            m.MarkAsNoLongerNeeded();
            if (p == null || !p.Exists()) return null;
            p.IsPersistent = true;
            return p;
        }

        private Vehicle SpawnBus(string model, Vector3 pos, float heading)
        {
            Model m = new Model(model);
            if (!m.IsInCdImage || !m.Request(1500)) { m.MarkAsNoLongerNeeded(); return null; }
            Vehicle v = Vehicle.Create(m, pos, heading);
            m.MarkAsNoLongerNeeded();
            if (v == null || !v.Exists()) return null;
            v.IsPersistent = true;
            Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, v, 5f);
            return v;
        }

        // A rider from the local population (the game's own pick for that district), or one of ours if that fails.
        private Ped SpawnRider(Vector3 pos, float heading, bool country)
        {
            Ped p = Ped.CreateRandom(pos);
            if (p != null && p.Exists() && !p.IsHuman) { p.Delete(); p = null; }
            if (p == null || !p.Exists())
            {
                string[] pool = country ? CountryModels : RiderModels;
                p = SpawnPed(pool[rng.Next(pool.Length)], pos, heading);
                if (p == null) return null;
            }
            p.IsPersistent = true;
            p.Heading = heading;
            p.BlockPermanentEvents = true;
            return p;
        }

        private static void Release(Ped p, bool walkAway)
        {
            if (p == null || !p.Exists()) return;
            p.BlockPermanentEvents = false;
            if (walkAway && !p.IsDead && !p.IsInVehicle())
            {
                p.Task.WanderAround(p.Position, 60f);
                p.KeepTaskWhenMarkedAsNoLongerNeeded = true;
            }
            p.MarkAsNoLongerNeeded();
        }

        private static int Seats(Vehicle v) { return Math.Max(0, Function.Call<int>(Hash.GET_VEHICLE_MAX_NUMBER_OF_PASSENGERS, v)); }

        // Bus doors are on the right (curb) side; models without right doors open whatever passenger doors they have.
        private static readonly VehicleDoorIndex[] RightDoors = { VehicleDoorIndex.FrontRightDoor, VehicleDoorIndex.BackRightDoor };

        private static void SetDoors(Vehicle v, bool open)
        {
            if (v == null || !v.Exists()) return;
            bool any = false;
            foreach (VehicleDoorIndex i in RightDoors)
            {
                if (!v.Doors.Contains(i)) continue;
                any = true;
                if (open) v.Doors[i].Open(false, false); else v.Doors[i].Close(false);
            }
            if (any) return;
            foreach (VehicleDoor d in v.Doors)
            {
                if (d.Index == VehicleDoorIndex.Hood || d.Index == VehicleDoorIndex.Trunk || d.Index == VehicleDoorIndex.FrontLeftDoor) continue;
                if (open) d.Open(false, false); else d.Close(false);
            }
        }

        private static bool Same(Ped a, Ped b) { return a != null && b != null && a.Exists() && b.Exists() && a.Handle == b.Handle; }

        private static float Flat(Vector3 a, Vector3 b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }

        private static Vector3 OnGround(Vector3 p)
        {
            float z;
            if (World.GetGroundHeight(p + new Vector3(0f, 0f, 3f), out z, GetGroundHeightMode.Normal)) p.Z = z;
            return p;
        }

        // =================================================================== career file and log
        private void LoadCareer()
        {
            try { if (File.Exists(SavePath)) career = Career.Parse(File.ReadAllText(SavePath)); }
            catch (Exception ex)
            {
                Log("LOAD_ERROR " + ex.Message);
                try { File.Copy(SavePath, SavePath + ".bak_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv), true); } catch (Exception ex2) { Log("BACKUP_ERROR " + ex2.Message); }
                career = new Career();
            }
        }

        private void SaveCareer()
        {
            try
            {
                string tmp = SavePath + ".tmp";
                File.WriteAllText(tmp, career.Serialize());
                if (File.Exists(SavePath)) File.Replace(tmp, SavePath, null); else File.Move(tmp, SavePath);
            }
            catch (Exception ex) { Log("SAVE_ERROR " + ex.Message); }
        }

        private static void Log(string line)
        {
            try
            {
                FileInfo fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 1024 * 1024) File.Delete(LogPath);
                File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss", Inv) + " " + line + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void Shutdown()
        {
            try { if (duty != null) EndShift("script stopped", false); } catch (Exception ex) { Log("SHUTDOWN_DUTY " + ex.Message); }
            try { if (ride != null) EndRide(); } catch (Exception ex) { Log("SHUTDOWN_RIDE " + ex.Message); }
            try
            {
                ClearFootBlips();
                if (depotBlip != null && depotBlip.Exists()) depotBlip.Delete();
            }
            catch (Exception ex) { Log("SHUTDOWN_BLIPS " + ex.Message); }
            AppDomain.CurrentDomain.SetData("TransitLS.OnDuty", false);
        }
    }
}
