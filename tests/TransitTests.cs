using System;
using System.Collections.Generic;
using TransitLS;

// Console tests of the pure rules and of the network data (no game needed). Exit code 1 if any check fails.
public static class TransitTests
{
    private static int pass, fail;

    private static void Check(bool ok, string what)
    {
        if (ok) pass++; else { fail++; Console.WriteLine("FAIL " + what); }
    }

    private static bool Near(double a, double b, double tol) { return Math.Abs(a - b) <= tol; }

    public static int Main()
    {
        Network(); Geometry(); Sides(); Fits(); Timetable(); Roads(); Demand(); Service(); Money(); Ride(); Save();
        Console.WriteLine("TESTS " + pass + " ok, " + fail + " failure(s)");
        return fail == 0 ? 0 : 1;
    }

    private static void Network()
    {
        Check(Rules.Stops.Length == Rules.DepotId + 1, "depot is the last stop");
        for (int i = 0; i < Rules.Stops.Length; i++) Check(Rules.Stops[i].Id == i, "id = index for stop " + i);
        Check(Rules.Stops[Rules.DepotId].Terminal, "depot is a terminal");
        int shelters = 0;
        foreach (StopDef s in Rules.Stops) if (!s.Terminal) shelters++;
        Check(shelters == 49, "49 shelters extracted from the game");
        Check(Rules.Lines.Length == 5, "4 city lines + 1 coach");
        foreach (LineDef l in Rules.Lines)
        {
            Check(l.Stops.Length >= 4, "line " + l.Code + " : at least 4 stops");
            HashSet<int> seen = new HashSet<int>();
            foreach (int id in l.Stops)
            {
                Check(id >= 0 && id < Rules.Stops.Length, "line " + l.Code + " : stop " + id + " valid");
                Check(seen.Add(id), "line " + l.Code + " : stop " + id + " only once");
            }
            Check(l.Intercity == (l.VehicleModel == "coach"), "line " + l.Code + " : consistent vehicle");
            Check(l.Intercity || !seen.Contains(Rules.DepotId), "city line " + l.Code + " without the depot");
        }
        LineDef d = Rules.Lines[Rules.Lines.Length - 1];
        Check(d.Intercity && d.Stops[0] == Rules.DepotId, "the coach starts from the depot");
        foreach (int id in d.Stops) Check(id == Rules.DepotId || Rules.Stops[id].Y > 6000f, "the coach serves Paleto Bay (" + id + ")");
    }

    private static void Geometry()
    {
        float x, y;
        Rules.Dir(0f, out x, out y);
        Check(Near(x, 0, 1e-5) && Near(y, 1, 1e-5), "heading 0 = north");
        Rules.Dir(90f, out x, out y);
        Check(Near(x, -1, 1e-5) && Near(y, 0, 1e-5), "heading 90 = west");
        Check(Near(Rules.HeadingOf(1f, 0f), -90, 1e-3), "toward the east = -90");
        Check(Near(Rules.Norm(270f), -90, 1e-4) && Near(Rules.Norm(-190f), 170, 1e-4) && Near(Rules.Norm(180f), 180, 1e-4), "heading normalisation");
        Check(Near(Rules.AngleDiff(10f, 350f), 20, 1e-4), "angle difference across north");
        for (float h = -170f; h < 180f; h += 37f)
        {
            Rules.Dir(h, out x, out y);
            Check(Near(Rules.AngleDiff(Rules.HeadingOf(x, y), h), 0, 1e-3), "heading round trip " + h);
        }
    }

    // Shelters facing each other across a street: each one's road lies behind its +Y axis, and they serve opposite ways.
    private static void Sides()
    {
        int[][] pairs = { new[] { 37, 22 }, new[] { 21, 20 }, new[] { 11, 10 } };
        foreach (int[] p in pairs)
        {
            StopDef a = Rules.Stops[p[0]], b = Rules.Stops[p[1]];
            float ax, ay, bx, by;
            Rules.Dir(a.Heading, out ax, out ay);
            Rules.Dir(b.Heading, out bx, out by);
            Check((b.X - a.X) * ax + (b.Y - a.Y) * ay < 0f, "pair " + p[0] + "/" + p[1] + " : the street is behind the shelter " + p[0]);
            Check((a.X - b.X) * bx + (a.Y - b.Y) * by < 0f, "pair " + p[0] + "/" + p[1] + " : the street is behind the shelter " + p[1]);
            Check(Math.Abs(Rules.AngleDiff(Rules.OfflineServe(a), Rules.OfflineServe(b))) > 150f, "pair " + p[0] + "/" + p[1] + " : opposite ways");
            // The served way keeps the shelter on the right: shelter side (+Y) = right of the travel direction.
            float tx, ty;
            Rules.Dir(Rules.OfflineServe(a), out tx, out ty);
            Check(ax * ty - ay * tx > .99f, "shelter " + p[0] + " on the right of the served way");
        }
        // Same street, same side (Little Seoul): both serve the same way.
        Check(Math.Abs(Rules.AngleDiff(Rules.OfflineServe(Rules.Stops[25]), Rules.OfflineServe(Rules.Stops[27]))) < 1f, "25 and 27 in the same direction");
    }

    private static void Fits()
    {
        // Bus at the origin heading north (0), front door 4 m ahead, right side 1.3 m: shelter 4 m to the right of the door.
        Check(Rules.StopFit(0f, 0f, 0f, 4f, 1.3f, 4f, 4f, 0f, false) == Fit.Ok, "shelter on the right of the door: OK");
        Check(Rules.StopFit(0f, 0f, 0f, 4f, 1.3f, -4f, 4f, 0f, false) == Fit.LeftSide, "shelter on the left");
        Check(Rules.StopFit(0f, 0f, 180f, 4f, 1.3f, -4f, -4f, 0f, false) == Fit.WrongWay, "bus going the wrong way");
        Check(Rules.StopFit(0f, 0f, 60f, 4f, 1.3f, 0.5f, 5.5f, 0f, false) == Fit.Skewed, "bus skewed");
        Check(Rules.StopFit(0f, 0f, 0f, 4f, 1.3f, 4f, 20f, 0f, false) == Fit.Far, "door too far from the shelter");
        Check(Rules.StopFit(0f, 0f, 0f, 4f, 1.3f, 9f, 4f, 0f, false) == Fit.Far, "bus too far from the curb");
        Check(Rules.StopFit(0f, 0f, 0f, 4f, 1.3f, 4f, 10f, 0f, false) == Fit.Ok, "door 6 m from the shelter: tolerated");
        Check(Rules.StopFit(0f, 0f, 123f, 4f, 1.3f, 20f, 20f, 0f, true) == Fit.Ok, "depot: anywhere in the yard");
        Check(Rules.StopFit(0f, 0f, 0f, 4f, 1.3f, 40f, 0f, 0f, true) == Fit.Far, "depot: outside the yard");
        // Rotated case: bus heading east (-90), right side is south.
        Check(Rules.StopFit(100f, 100f, -90f, 4f, 1.3f, 104f, 96f, -90f, false) == Fit.Ok, "bus heading east, shelter to the south: OK");
    }

    private static void Timetable()
    {
        int[] t = Rules.Timetable(new[] { 300f, 800f, 2000f }, false);
        Check(t.Length == 4 && t[0] == 0, "timetable: 1 departure per stop + return");
        for (int i = 1; i < t.Length; i++) Check(t[i] > t[i - 1], "increasing timetable " + i);
        Check(Near(Rules.SegmentMs(300f, false) / 1000.0, 1.35 * 300 / 7.25 + 20, .01), "300 m city: 56 s of driving + 20 s at the stop");
        Check(Rules.SchedSpeed(10000f, false) == 15f && Rules.SchedSpeed(10000f, true) == 24f, "commercial speed capped");
        Check(Rules.SchedSpeed(0f, false) == 7f, "commercial speed floor");
        Check(Rules.LayoverMs(600000, false) == 120000 && Rules.LayoverMs(2400000, false) == 300000, "layover: 2 min or 1/8 of the run");
        Check(Rules.LayoverMs(600000, true) == 300000, "coach layover: 5 min");
        Check(Rules.Classify(-60000) == Punctuality.OnTime && Rules.Classify(-60001) == Punctuality.Early, "early: more than one minute");
        Check(Rules.Classify(300000) == Punctuality.OnTime && Rules.Classify(300001) == Punctuality.Late, "late: more than 5 minutes");
        Check(Rules.Clock(83000) == "1:23" && Rules.Clock(-5000) == "-0:05", "m:ss display");
    }

    private static void Roads()
    {
        Check(Rules.BusLimitKmh("Del Perro Fwy") == 89, "freeway: bus limited to 55 mph");
        Check(Rules.BusLimitKmh("Route 68") == 89, "route 68: 89");
        Check(Rules.BusLimitKmh("Vespucci Blvd") == 64, "boulevard: 64");
        Check(Rules.BusLimitKmh("Senora Rd") == 72, "rural road: 72");
        Check(Rules.BusLimitKmh("Grove St") == 48, "street: 48");
        Check(Rules.BusLimitKmh(null) == 48, "unknown street: 48");
    }

    private static void Demand()
    {
        Random rng = new Random(7);
        double sum = 0;
        for (int i = 0; i < 20000; i++) sum += Rules.Poisson(rng, 2.4, 50);
        Check(Near(sum / 20000, 2.4, .1), "Poisson: mean 2.4");
        bool capped = true;
        for (int i = 0; i < 5000; i++) if (Rules.Poisson(rng, 6, 5) > 5) capped = false;
        Check(capped, "Poisson: cap respected");
        Check(Rules.Poisson(rng, 0, 5) == 0 && Rules.Poisson(rng, 3, 0) == 0, "Poisson: zero");
        Check(Rules.BoardingRate(8, false) > Rules.BoardingRate(12, false) && Rules.BoardingRate(3, false) < Rules.BoardingRate(12, false), "rush hours");
        Check(Rules.BoardingRate(17, true) < Rules.BoardingRate(17, false), "fewer people on the coach");
        double trips = 0;
        bool inRange = true;
        for (int i = 0; i < 20000; i++)
        {
            int dst = Rules.PickDestination(rng, 3, 100);
            if (dst < 4 || dst > 100) inRange = false;
            trips += dst - 3;
        }
        Check(inRange, "destination after the boarding stop");
        Check(Near(trips / 20000, 4, .15), "average trip: 4 stops");
        Check(Rules.PickDestination(rng, 8, 9) == 9, "end of run: gets off at the terminus");
    }

    private static void Service()
    {
        Check(Rules.HeadwayMinutes(8, false) == 8 && Rules.HeadwayMinutes(12, false) == 12 && Rules.HeadwayMinutes(3, false) == 60, "city frequencies");
        Check(Rules.HeadwayMinutes(23, true) == 0 && Rules.HeadwayMinutes(10, true) == 120, "coach: 6:00 to 22:00");
        bool ok = true;
        for (int i = 0; i < 100; i++) { int m = Rules.MinutesUntilBus(8 * 60, false, i / 100.0); if (m < 1 || m > 8) ok = false; }
        Check(ok, "rush-hour wait: 1 to 8 min");
        Check(Rules.MinutesUntilBus(23 * 60, true, 0) == 421, "coach at 23:00: first coach at 6:00");
        Check(Rules.MinutesUntilBus(5 * 60 + 30, true, 0) == 31, "coach at 5:30: 30 min");
    }

    private static void Money()
    {
        Check(Rules.FareDollars(1.75f) == 2 && Rules.FareDollars(18.5f) == 19 && Rules.FareDollars(.2f) == 1, "tickets in whole dollars");
        int bonus;
        Check(Rules.ShiftPay(120, 27.5, .9, 90, out bonus) == 61 && bonus == 6, "2 h at $27.50 + 10 % bonus");
        Check(Rules.ShiftPay(120, 27.5, .8, 90, out bonus) == 55 && bonus == 0, "no bonus below 85 % punctuality");
        Check(Rules.ShiftPay(120, 27.5, .9, 84, out bonus) == 55 && bonus == 0, "no bonus below 85 comfort");
        Check(Rules.ShiftPay(-5, 27.5, 1, 100, out bonus) == 0, "no negative pay");
        Check(Rules.Stars(100, 1) == 5 && Rules.Stars(0, 0) == 1 && Rules.Stars(80, .8) == 4, "rating out of 5");
    }

    private static void Ride()
    {
        Comfort c = new Comfort();
        Check(c.Feed(-3.2f, 0f, 1000, true) == Jolt.Brake && c.Score == 96 && c.Harsh == 1, "hard braking: -4");
        Check(c.Feed(-3.2f, 0f, 1100, true) == Jolt.None && c.Score == 96, "only one event per jolt");
        c.Feed(0f, 0f, 1200, true);
        Check(c.Feed(-2.0f, 0f, 4000, true) == Jolt.Brake && c.Score == 95 && c.Mild == 1, "sharp braking: -1");
        c.Feed(0f, 0f, 4100, true);
        Check(c.Feed(0f, 3.0f, 7000, false) == Jolt.None && c.Score == 95, "nobody aboard: no complaint");
        c.Feed(0f, 0f, 7100, true);
        Check(c.Feed(2.1f, 0f, 10000, true) == Jolt.Accel && c.Score == 91, "hard start");
        c.Feed(0f, 0f, 10100, true);
        Check(c.Feed(0f, -3.0f, 13000, true) == Jolt.Turn && c.Score == 87, "hard turn (left)");
        Check(c.Feed(.5f, .5f, 20000, true) == Jolt.None, "smooth driving");
        c.Penalty(500);
        Check(c.Score == 0, "comfort never negative");
    }

    private static void Save()
    {
        Career k = new Career { Shifts = 3, Runs = 7, Passengers = 120, Stops = 60, OnTime = 51, Incidents = 1, Rides = 4, Km = 42.125, Earned = 812, StarsSum = 12, Rated = 3 };
        Career b = Career.Parse(k.Serialize());
        Check(b.Shifts == 3 && b.Runs == 7 && b.Passengers == 120 && b.Stops == 60 && b.OnTime == 51 && b.Incidents == 1 && b.Rides == 4, "career: counters");
        Check(Near(b.Km, 42.125, 1e-9) && b.Earned == 812 && b.StarsSum == 12 && b.Rated == 3, "career: km, earnings, ratings");
        Career z = Career.Parse("shifts=abc\nkm=-4\nearned=9e99\n\njunk");
        Check(z.Shifts == 0 && z.Km == 0 && z.Earned == 0, "damaged career file: defaults");
        Check(Career.Parse(null).Runs == 0, "no file");
    }
}
