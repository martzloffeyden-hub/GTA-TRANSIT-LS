using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TransitLS
{
    // Pure rules of Transit LS (no game calls): network, stop geometry, timetable, punctuality, ride comfort,
    // demand, fares, pay and the career file. Compiled into the console tests as well as the mod.

    public sealed class StopDef
    {
        public readonly int Id;
        public readonly float X, Y, Z, Heading;
        public readonly string Model;   // null = terminal (depot yard), no shelter

        public StopDef(int id, float x, float y, float z, float heading, string model)
        {
            Id = id; X = x; Y = y; Z = z; Heading = heading; Model = model;
        }

        public bool Terminal { get { return Model == null; } }
    }

    public sealed class LineDef
    {
        public readonly string Code, VehicleModel;
        public readonly bool Intercity;
        public readonly int[] Stops;    // a loop: after the last stop the bus returns to the first one

        public LineDef(string code, string vehicleModel, bool intercity, int[] stops)
        {
            Code = code; VehicleModel = vehicleModel; Intercity = intercity; Stops = stops;
        }
    }

    public enum Fit { Ok, Far, LeftSide, WrongWay, Skewed }
    public enum Punctuality { Early, OnTime, Late }
    public enum RoadKind { Street, Avenue, Rural, Highway, Freeway }
    public enum Jolt { None, Brake, Accel, Turn }

    public static partial class Rules
    {
        public const float TerminalRadius = 35f;
        public const int EarlyLimitMs = 60000, LateLimitMs = 300000;   // US transit on-time window: 1 min early .. 5 min late
        public const int BusMaxKmh = 89;                              // CVC 22406: buses 55 mph

        public static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

        // ------------------------------------------------------------------ geometry (GTA: heading 0 = north/+Y, 90 = west)
        public static void Dir(float heading, out float x, out float y)
        {
            double r = heading * Math.PI / 180.0;
            x = (float)-Math.Sin(r);
            y = (float)Math.Cos(r);
        }

        public static float Norm(float h)
        {
            h %= 360f;
            if (h > 180f) h -= 360f;
            if (h <= -180f) h += 360f;
            return h;
        }

        public static float AngleDiff(float a, float b) { return Norm(a - b); }

        public static float HeadingOf(float dx, float dy) { return (float)(Math.Atan2(-dx, dy) * 180.0 / Math.PI); }

        // Travel direction a shelter serves, from the shelter alone: the road lies behind its +Y axis (checked on three
        // pairs of shelters facing each other across a street) and US buses open on the right. The mod prefers the road node.
        public static float OfflineServe(StopDef s) { return s.Terminal ? 0f : Norm(s.Heading + 90f); }

        // Bus frame test, from the bus origin: the shelter must stand beside the front door, on the right (doors side),
        // with the bus parallel to the curb and going the served way. doorLon = front door distance ahead of the origin,
        // rightEdge = right side distance from the origin.
        public static Fit StopFit(float busX, float busY, float busHeading, float doorLon, float rightEdge,
                                  float shelterX, float shelterY, float serveHeading, bool terminal)
        {
            float dx = shelterX - busX, dy = shelterY - busY;
            if (terminal) return dx * dx + dy * dy <= TerminalRadius * TerminalRadius ? Fit.Ok : Fit.Far;
            float fx, fy;
            Dir(busHeading, out fx, out fy);
            float lon = dx * fx + dy * fy, lat = dx * fy - dy * fx;   // right vector = (fy, -fx)
            if (Math.Abs(lon - doorLon) > 7f || Math.Abs(lat) > rightEdge + 6.5f) return Fit.Far;
            float skew = Math.Abs(AngleDiff(busHeading, serveHeading));
            if (skew > 145f) return Fit.WrongWay;
            if (lat < 0f) return Fit.LeftSide;
            return skew > 35f ? Fit.Skewed : Fit.Ok;
        }

        // ------------------------------------------------------------------ timetable (real seconds: map distances are metres)
        public static float SchedSpeed(float straight, bool intercity)
        {
            return Clamp(6.5f + straight / 400f, 7f, intercity ? 24f : 15f);
        }

        // One segment = drive (road distance ~ 1.35 x straight line) + the dwell at the next stop.
        public static int SegmentMs(float straight, bool intercity)
        {
            float road = 1.35f * straight;
            return (int)((road / SchedSpeed(straight, intercity) + (intercity ? 40f : 20f)) * 1000f);
        }

        // hops[i] = straight distance from stop i to stop i+1 (the last hop closes the loop). Result[k] = scheduled
        // departure of stop k after the run start; Result[n] = arrival back at the first stop.
        public static int[] Timetable(float[] hops, bool intercity)
        {
            int[] t = new int[hops.Length + 1];
            for (int i = 0; i < hops.Length; i++) t[i + 1] = t[i] + SegmentMs(hops[i], intercity);
            return t;
        }

        // Recovery time at the terminus: at least 2 min (coach 5 min), or 1/8 of the run.
        public static int LayoverMs(int runMs, bool intercity) { return Math.Max(intercity ? 300000 : 120000, runMs / 8); }

        public static Punctuality Classify(int deviationMs)
        {
            if (deviationMs < -EarlyLimitMs) return Punctuality.Early;
            return deviationMs > LateLimitMs ? Punctuality.Late : Punctuality.OnTime;
        }

        public static string Clock(int ms)
        {
            int s = Math.Abs(ms) / 1000;
            return (ms < 0 ? "-" : "") + (s / 60) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ roads and limits
        // Same classification and numbers as HumanTrafficAI V5 / Code Route (the LIMITE sign the player sees).
        public static RoadKind ClassifyRoad(string street)
        {
            if (string.IsNullOrEmpty(street)) return RoadKind.Street;
            string s = " " + street.ToLowerInvariant() + " ";
            if (s.Contains(" fwy ") || s.Contains("freeway")) return RoadKind.Freeway;
            if (s.Contains(" hwy ") || s.Contains("highway") || s.Contains(" route ") || s.Contains("interstate")) return RoadKind.Highway;
            if (s.Contains(" blvd ") || s.Contains("boulevard") || s.Contains(" ave ") || s.Contains("avenue") || s.Contains(" pkwy ") || s.Contains("parkway")) return RoadKind.Avenue;
            if (s.Contains(" rd ") || s.Contains(" road ") || s.Contains(" trail ")) return RoadKind.Rural;
            return RoadKind.Street;
        }

        public static int LimitKmh(RoadKind k)
        {
            switch (k)
            {
                case RoadKind.Freeway: return 105;
                case RoadKind.Highway: return 89;
                case RoadKind.Rural: return 72;
                case RoadKind.Avenue: return 64;
                default: return 48;
            }
        }

        public static int BusLimitKmh(string street) { return Math.Min(LimitKmh(ClassifyRoad(street)), BusMaxKmh); }

        // ------------------------------------------------------------------ demand
        // Mean riders waiting at a stop when the bus comes, by hour (two rush hours, a quiet night).
        public static double BoardingRate(int hour, bool intercity)
        {
            double r;
            if (hour < 5) r = .3;
            else if (hour < 6) r = .8;
            else if (hour < 9) r = 2.4;
            else if (hour < 15) r = 1.3;
            else if (hour < 19) r = 2.6;
            else if (hour < 22) r = 1.1;
            else r = .6;
            return intercity ? r * .7 : r;
        }

        public static int Poisson(Random rng, double lambda, int cap)
        {
            if (lambda <= 0 || cap <= 0) return 0;
            double l = Math.Exp(-lambda), p = 1;
            int k = 0;
            do { k++; p *= rng.NextDouble(); } while (p > l && k <= cap + 1);
            return Math.Min(k - 1, cap);
        }

        // Where a new rider gets off: geometric trip length, 4 stops on average, never past the end of the run.
        public static int PickDestination(Random rng, int current, int last)
        {
            int k = current + 1;
            while (k < last && rng.NextDouble() > .25) k++;
            return Math.Min(k, last);
        }

        // Game minutes between two buses at a stop (owl service at night); 0 = no service at this hour.
        public static int HeadwayMinutes(int hour, bool intercity)
        {
            if (intercity) return hour >= 6 && hour < 22 ? 120 : 0;
            if (hour >= 1 && hour < 5) return 60;
            if ((hour >= 6 && hour < 9) || (hour >= 15 && hour < 19)) return 8;
            if (hour >= 9 && hour < 15) return 12;
            if (hour >= 19 && hour < 23) return 15;
            return 30;
        }

        // Game minutes until the next bus for someone who just reached the stop (u = random 0..1).
        public static int MinutesUntilBus(int minuteOfDay, bool intercity, double u)
        {
            int hw = HeadwayMinutes(minuteOfDay / 60 % 24, intercity);
            if (hw > 0) return 1 + (int)(u * hw);
            int until = ((6 * 60 - minuteOfDay) % 1440 + 1440) % 1440;   // first coach of the day at 06:00
            return until + 1 + (int)(u * 30);
        }

        // ------------------------------------------------------------------ money
        // GTA money is whole dollars: the fare is charged rounded to the nearest dollar (1.75 -> 2).
        public static int FareDollars(float fare) { return Math.Max(1, (int)Math.Round(fare, MidpointRounding.AwayFromZero)); }

        // Wage per game hour on duty; 10 % bonus for a clean shift (>= 85 % on time and comfort >= 85).
        public static int ShiftPay(double dutyGameMinutes, double hourlyRate, double punctual, int comfort, out int bonus)
        {
            double basePay = Math.Max(0, dutyGameMinutes) / 60.0 * hourlyRate;
            bonus = punctual >= .85 && comfort >= 85 ? (int)Math.Round(basePay * .10) : 0;
            return (int)Math.Round(basePay) + bonus;
        }

        public static int Stars(int comfort, double punctual)
        {
            double s = comfort / 100.0 * 2.5 + punctual * 2.5;
            return Math.Max(1, Math.Min(5, (int)Math.Round(s)));
        }
    }

    // Ride quality felt by the passengers, from the smoothed acceleration of the bus (m/s^2).
    // Telematics thresholds used for buses: harsh braking 0.3 g, harsh acceleration 0.2 g, harsh cornering 0.3 g;
    // standing passengers start to feel unsafe around 1.5-2 m/s^2 (mild).
    public sealed class Comfort
    {
        public const float HarshBrake = 2.9f, HarshAccel = 2.0f, HarshTurn = 2.9f;
        public const float MildBrake = 1.8f, MildAccel = 1.5f, MildTurn = 2.0f;
        public int Score = 100, Harsh, Mild;
        private int lastMs = -100000;
        private bool inEvent;

        // lon > 0 = accelerating, < 0 = braking; lat = sideways. Returns the jolt to complain about, or None.
        public Jolt Feed(float lon, float lat, int nowMs, bool passengers)
        {
            float brake = -lon, accel = lon, turn = Math.Abs(lat);
            Jolt kind = Jolt.None;
            bool harsh = false;
            if (brake > HarshBrake) { kind = Jolt.Brake; harsh = true; }
            else if (accel > HarshAccel) { kind = Jolt.Accel; harsh = true; }
            else if (turn > HarshTurn) { kind = Jolt.Turn; harsh = true; }
            else if (brake > MildBrake) kind = Jolt.Brake;
            else if (accel > MildAccel) kind = Jolt.Accel;
            else if (turn > MildTurn) kind = Jolt.Turn;
            if (kind == Jolt.None)
            {
                if (inEvent && brake < 1.2f && accel < 1.0f && turn < 1.3f) inEvent = false;
                return Jolt.None;
            }
            if (inEvent || nowMs - lastMs < 2500) return Jolt.None;   // one event per jolt, not one per frame
            inEvent = true;
            lastMs = nowMs;
            if (!passengers) return Jolt.None;                       // nobody aboard to feel it
            if (harsh) { Harsh++; Penalty(4); } else { Mild++; Penalty(1); }
            return kind;
        }

        public void Penalty(int points) { Score = Math.Max(0, Score - points); }
    }

    // Driver career, saved in scripts\TransitLS.carriere (key=value lines, invariant culture).
    public sealed class Career
    {
        public int Shifts, Runs, Passengers, Stops, OnTime, Incidents, Rides;
        public double Km;
        public long Earned;
        public int StarsSum, Rated;

        public string Serialize()
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            StringBuilder b = new StringBuilder();
            b.Append("shifts=").Append(Shifts).Append("\r\n");
            b.Append("runs=").Append(Runs).Append("\r\n");
            b.Append("passengers=").Append(Passengers).Append("\r\n");
            b.Append("stops=").Append(Stops).Append("\r\n");
            b.Append("ontime=").Append(OnTime).Append("\r\n");
            b.Append("incidents=").Append(Incidents).Append("\r\n");
            b.Append("rides=").Append(Rides).Append("\r\n");
            b.Append("km=").Append(Km.ToString("0.###", c)).Append("\r\n");
            b.Append("earned=").Append(Earned).Append("\r\n");
            b.Append("stars=").Append(StarsSum).Append("\r\n");
            b.Append("rated=").Append(Rated).Append("\r\n");
            return b.ToString();
        }

        public static Career Parse(string text)
        {
            Career k = new Career();
            Dictionary<string, string> d = new Dictionary<string, string>();
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq > 0) d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            k.Shifts = Int(d, "shifts"); k.Runs = Int(d, "runs"); k.Passengers = Int(d, "passengers");
            k.Stops = Int(d, "stops"); k.OnTime = Int(d, "ontime"); k.Incidents = Int(d, "incidents"); k.Rides = Int(d, "rides");
            k.StarsSum = Int(d, "stars"); k.Rated = Int(d, "rated");
            string v;
            double km;
            if (d.TryGetValue("km", out v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out km)) k.Km = Math.Max(0, km);
            long e;
            if (d.TryGetValue("earned", out v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out e)) k.Earned = Math.Max(0, e);
            return k;
        }

        private static int Int(Dictionary<string, string> d, string key)
        {
            string v;
            int i;
            return d.TryGetValue(key, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) ? Math.Max(0, i) : 0;
        }
    }
}
