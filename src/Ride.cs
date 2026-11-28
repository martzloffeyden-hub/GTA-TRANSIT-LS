using System;
using System.Collections.Generic;
using GTA;
using GTA.Math;
using GTA.Native;

namespace TransitLS
{
    // RIDER: wait at a shelter served by a line; a real bus (LS Transit, or the Dashound coach) appears out of sight down
    // the line and drives to you on the road network. Board through the doors (action key): the fare is charged when you
    // sit down. Ring (action key) to get off at the next stop. The driver stops where someone waits or rings, and passes
    // the other stops, like a real bus.
    public sealed partial class TransitScript
    {
        private sealed class Ride
        {
            public LineDef Line;
            public int LineIndex, Home;     // Home = index in the line of the stop where the player waits
            public int State;               // 0 waiting, 1 bus coming, 2 doors open at the player's stop, 3 riding, 4 got off
            public int DueAt, Tries, StateAt, DwellUntil, Fare;
            public Vehicle Bus;
            public Ped Driver;
            public readonly List<Ped> Others = new List<Ped>(), StopWaiting = new List<Ped>(), Leaving = new List<Ped>();
            public int Cur;                 // index in the line of the stop the bus drives to
            public bool Requested, Boarding, Decided, WillStop, AlightOne, AtStop;
            public Blip Blip;
            public Vector3 Target;
            public float BestDist = float.MaxValue;
            public int ProgressAt, DriveIssuedAt;
        }

        private void StartWaiting(Ped me, int stopId, int now)
        {
            Ride r = new Ride { LineIndex = linesAt[stopId][0] };
            r.Line = Rules.Lines[r.LineIndex];
            r.Home = Array.IndexOf(r.Line.Stops, stopId);
            ride = r;
            Schedule(r, now);
        }

        private void Schedule(Ride r, int now)
        {
            int minutes = Rules.MinutesUntilBus(MinuteOfDay(), r.Line.Intercity, rng.NextDouble());
            // The bus is created about 30 s of driving away, so it reaches the stop at the announced time.
            r.DueAt = now + Math.Max(1000, minutes * MsPerMinute() - 30000);
            r.State = 0;
            r.Tries = 0;
            r.StateAt = now;
            r.Boarding = false;
            r.AtStop = false;
            r.Fare = Rules.FareDollars(r.Line.Intercity ? fareCoach : fareUrban);
            StopDef home = Rules.Stops[r.Line.Stops[r.Home]];
            int lines = linesAt[home.Id].Count;
            Notify("~y~" + LineName(r.Line) + "~s~ - stop " + GeoOf(home, new Vector3(home.X, home.Y, home.Z)).Name + " : next " + (r.Line.Intercity ? "coach" : "bus") +
                   " around ~b~" + GameTimeIn(minutes) + "~s~. " + FareText(r) + ". " + KeyName(menuKey) + (lines > 1 ? " : other line / stop waiting." : " : stop waiting."));
        }

        private string FareText(Ride r)
        {
            float real = r.Line.Intercity ? fareCoach : fareUrban;
            return "Ticket " + r.Fare + " $" + (Math.Abs(real - r.Fare) > .001f ? " (fare " + real.ToString("0.00", Inv) + " $ rounded)" : "");
        }

        private void RideMenu(Ped me, int now)
        {
            Ride r = ride;
            if (r.State == 0)
            {
                int id = r.Line.Stops[r.Home];
                List<int> ls = linesAt[id];
                int pos = ls.IndexOf(r.LineIndex);
                if (pos >= 0 && pos < ls.Count - 1)
                {
                    r.LineIndex = ls[pos + 1];
                    r.Line = Rules.Lines[r.LineIndex];
                    r.Home = Array.IndexOf(r.Line.Stops, id);
                    Schedule(r, now);
                    return;
                }
                Notify("You are no longer waiting for the bus.");
                EndRide();
                return;
            }
            if (r.State == 1 || (r.State == 2 && !r.Boarding)) { Notify("You are no longer waiting for the bus."); EndRide(); return; }
            if (r.State == 3) Notify(LineName(r.Line) + " - next stop: " + GeoOf(Rules.Stops[r.Line.Stops[r.Cur]], me.Position).Name + ". " + KeyName(actionKey) + " : request the stop.");
        }

        private void RideAction(Ped me, int now)
        {
            Ride r = ride;
            switch (r.State)
            {
                case 0:
                    Say("The next " + (r.Line.Intercity ? "coach" : "bus") + " passes around " + GameTimeIn((r.DueAt + 30000 - now) / MsPerMinute()) + ".");
                    break;
                case 1:
                    Say("The bus is arriving.");
                    break;
                case 2:
                    Board(me, r, now);
                    break;
                case 3:
                    if (r.AtStop) { me.Task.LeaveVehicle(r.Bus, LeaveVehicleFlags.None); r.DwellUntil = Math.Max(r.DwellUntil, now + 6000); break; }
                    if (r.Requested) break;
                    r.Requested = true;
                    Bell();
                    Say("~y~Stop requested~s~ : " + GeoOf(Rules.Stops[r.Line.Stops[r.Cur]], me.Position).Name + ".");
                    break;
            }
        }

        private void Board(Ped me, Ride r, int now)
        {
            if (r.Boarding) return;
            if (Game.Player.Money < r.Fare) { Say("Not enough money for the ticket (" + r.Fare + " $)."); return; }
            int seats = Seats(r.Bus), seat = -1;
            for (int i = seats - 1; i >= 0 && seat < 0; i--) if (r.Bus.IsSeatFree((VehicleSeat)i)) seat = i;
            if (seat < 0) { Say("Bus full: wait for the next one."); return; }
            me.Task.EnterVehicle(r.Bus, (VehicleSeat)seat, 20000, 1f, EnterVehicleFlags.None);
            r.Boarding = true;
            r.StateAt = now;
            r.DwellUntil = Math.Max(r.DwellUntil, now + 20000);
        }

        private void Seated(Ride r, int now)
        {
            Game.Player.Money -= r.Fare;
            career.Rides++;
            SaveCareer();
            r.State = 3;
            r.Boarding = false;
            r.Requested = false;
            r.DwellUntil = Math.Min(r.DwellUntil, now + 4000);
            Notify("Ticket paid: " + r.Fare + " $. " + KeyName(actionKey) + " : request the next stop.");
        }

        // =================================================================== tick
        private void RideTick(Ped me, int now)
        {
            Ride r = ride;
            if (Blocked(me)) { EndRide(); return; }
            StopDef home = Rules.Stops[r.Line.Stops[r.Home]];
            Vector3 homePos = new Vector3(home.X, home.Y, home.Z);
            if (r.State >= 1 && (r.Bus == null || !r.Bus.Exists() || r.Bus.IsDead || r.Driver == null || !r.Driver.Exists() || r.Driver.IsDead || !Same(r.Bus.Driver, r.Driver)))
            {
                bool mine = r.Bus != null && r.Bus.Exists() && Same(r.Bus.Driver, me);
                Notify(mine ? "You took the wheel of the bus: this is no longer a passenger trip." : "Service interrupted on this line.");
                EndRide();
                return;
            }
            switch (r.State)
            {
                case 0:
                    if (me.IsInVehicle() || Flat(me.Position, homePos) > 30f) { Notify("You left the stop: you are no longer waiting for the bus."); EndRide(); return; }
                    if (now >= r.DueAt) SpawnRideBus(r, me, now);
                    break;
                case 1:
                    if (Flat(me.Position, homePos) > 60f) { Notify("You left the stop: you are no longer waiting for the bus."); EndRide(); return; }
                    if (Approach(r, home, now)) { OpenAtStop(r, now, false); r.State = 2; r.DwellUntil = now + 20000; r.StateAt = now; }
                    break;
                case 2:
                    LeavingTick(r);
                    if (me.IsInVehicle(r.Bus)) { Seated(r, now); break; }
                    if (r.Boarding && now - r.StateAt > 20000) r.Boarding = false;   // never reached the door
                    if (!r.Boarding) Prompt(KeyName(actionKey) + " : board (" + FareText(r) + "). ~r~F~s~ would steal the bus.");
                    if (now > r.DwellUntil && !r.Boarding)
                    {
                        Notify("The bus left without you.");
                        LeaveStop(r, now);
                        ReleaseRideBus(r);
                        Schedule(r, now);
                    }
                    break;
                case 3:
                    if (!me.IsInVehicle(r.Bus)) { r.State = 4; r.StateAt = now; Notify("You got off the bus."); break; }
                    RideOn(r, me, now);
                    break;
                case 4:
                    LeavingTick(r);
                    if (r.AtStop && now > r.DwellUntil) LeaveStop(r, now);
                    if (Flat(me.Position, r.Bus.Position) > 150f || now - r.StateAt > 45000) EndRide();
                    break;
            }
        }

        private void RideOn(Ride r, Ped me, int now)
        {
            int n = r.Line.Stops.Length;
            if (r.AtStop)
            {
                LeavingTick(r);
                Prompt(KeyName(actionKey) + " : get off here");
                if (now > r.DwellUntil && r.Leaving.Count == 0) LeaveStop(r, now);
                return;
            }
            StopDef s = Rules.Stops[r.Line.Stops[r.Cur]];
            Geo g = GeoOf(s, r.Bus.Position);
            float d = Flat(r.Bus.Position, g.Point);
            if (!r.Decided && d < 200f)
            {
                // Seen from 200 m: is anyone waiting, does anyone aboard want to get off?
                r.Decided = true;
                int wait = Rules.Poisson(rng, Rules.BoardingRate(Hour(), r.Line.Intercity) * .6, 3);
                SpawnStopRiders(r, s, g, wait);
                r.AlightOne = r.Others.Count > 0 && rng.NextDouble() < .35;
                r.WillStop = r.StopWaiting.Count > 0 || r.AlightOne || s.Terminal;
            }
            if (r.Decided && !r.WillStop && !r.Requested && d < 40f)
            {
                r.Cur = (r.Cur + 1) % n;   // nobody waits, nobody rang: the driver goes on
                r.Decided = false;
                DriveTo(r, GeoOf(Rules.Stops[r.Line.Stops[r.Cur]], r.Bus.Position).Point, now);
                return;
            }
            if (!Approach(r, s, now)) return;
            bool getOff = r.Requested;
            OpenAtStop(r, now, r.AlightOne);
            if (getOff) { me.Task.LeaveVehicle(r.Bus, LeaveVehicleFlags.None); r.Requested = false; }
        }

        // Drives toward a stop; true once the bus stands at it.
        private bool Approach(Ride r, StopDef s, int now)
        {
            Geo g = GeoOf(s, r.Bus.Position);
            float d = Flat(r.Bus.Position, g.Point);
            if (r.DriveIssuedAt == 0 || Flat(r.Target, g.Point) > 2f || now - r.ProgressAt > 30000) DriveTo(r, g.Point, now);
            if (d < r.BestDist - 5f) { r.BestDist = d; r.ProgressAt = now; }
            return d < 16f && r.Bus.Speed < .8f;
        }

        private void DriveTo(Ride r, Vector3 p, int now)
        {
            Function.Call(Hash.TASK_VEHICLE_DRIVE_TO_COORD_LONGRANGE, r.Driver, r.Bus, p.X, p.Y, p.Z, r.Line.Intercity ? 24f : 13f, NormalDriving, 4f);
            r.DriveIssuedAt = now;
            r.Target = p;
            r.ProgressAt = now;
            r.BestDist = Flat(r.Bus.Position, p);
        }

        private void OpenAtStop(Ride r, int now, bool alight)
        {
            r.AtStop = true;
            SetDoors(r.Bus, true);
            r.DwellUntil = now + 12000 + rng.Next(6000);
            if (alight)
            {
                for (int i = r.Others.Count - 1; i >= 0 && r.Leaving.Count < 2; i--)
                {
                    Ped p = r.Others[i];
                    if (p == null || !p.Exists() || !p.IsInVehicle(r.Bus)) continue;
                    p.Task.LeaveVehicle(r.Bus, LeaveVehicleFlags.None);
                    r.Others.RemoveAt(i);
                    r.Leaving.Add(p);
                    if (rng.NextDouble() < .5) break;
                }
            }
            int seats = Seats(r.Bus);
            foreach (Ped w in r.StopWaiting)
            {
                if (w == null || !w.Exists() || w.IsDead) continue;
                int seat = -1;
                for (int i = 0; i < seats && seat < 0; i++) if (r.Bus.IsSeatFree((VehicleSeat)i)) seat = i;
                if (seat < 0 || r.Others.Count >= maxOnboard) { Release(w, true); continue; }
                w.Task.ClearAll();
                w.Task.EnterVehicle(r.Bus, (VehicleSeat)seat, 20000, 1f, EnterVehicleFlags.None);
                r.Others.Add(w);
            }
            r.StopWaiting.Clear();
        }

        private static void LeavingTick(Ride r)
        {
            for (int i = r.Leaving.Count - 1; i >= 0; i--)
            {
                Ped p = r.Leaving[i];
                if (p == null || !p.Exists() || p.IsDead) { r.Leaving.RemoveAt(i); continue; }
                if (p.IsInVehicle(r.Bus)) continue;
                Release(p, true);
                r.Leaving.RemoveAt(i);
            }
        }

        private void LeaveStop(Ride r, int now)
        {
            r.AtStop = false;
            if (r.Bus == null || !r.Bus.Exists()) return;
            SetDoors(r.Bus, false);
            for (int i = r.Others.Count - 1; i >= 0; i--)
            {
                Ped p = r.Others[i];
                if (p != null && p.Exists() && !p.IsDead && p.IsInVehicle(r.Bus)) continue;
                Release(p, true);   // did not make it aboard
                r.Others.RemoveAt(i);
            }
            foreach (Ped w in r.StopWaiting) Release(w, true);
            r.StopWaiting.Clear();
            int n = r.Line.Stops.Length;
            r.Cur = (r.Cur + 1) % n;
            r.Decided = false;
            r.WillStop = false;
            DriveTo(r, GeoOf(Rules.Stops[r.Line.Stops[r.Cur]], r.Bus.Position).Point, now);
        }

        // =================================================================== the bus itself
        private void SpawnRideBus(Ride r, Ped me, int now)
        {
            int n = r.Line.Stops.Length;
            StopDef home = Rules.Stops[r.Line.Stops[r.Home]];
            Geo g = GeoOf(home, me.Position);
            StopDef prev = Rules.Stops[r.Line.Stops[(r.Home - 1 + n) % n]];
            Vector3 dir = new Vector3(prev.X - g.Point.X, prev.Y - g.Point.Y, 0f);
            if (dir.Length() < 1f) dir = -g.Away;
            dir.Normalize();
            Vector3 at = Vector3.Zero;
            float heading = 0f;
            bool found = false;
            foreach (float back in new[] { 260f, 340f, 420f, 200f })
            {
                Vector3 c = g.Point + dir * back;
                if (!Function.Call<bool>(Hash.GET_CLOSEST_VEHICLE_NODE_WITH_HEADING, c.X, c.Y, c.Z, outP, outH, 1, 3f, 0)) continue;
                Vector3 p = outP.GetResult<Vector3>();
                float nh = outH.GetResult<float>();
                if (Flat(p, me.Position) < 140f) continue;
                // Out of sight first; after a few tries any node far enough will do.
                if (r.Tries < 4 && Function.Call<bool>(Hash.IS_SPHERE_VISIBLE, p.X, p.Y, p.Z, 8f)) continue;
                if (Math.Abs(Rules.AngleDiff(nh, Rules.HeadingOf(g.Point.X - p.X, g.Point.Y - p.Y))) > 90f) nh += 180f;
                at = p;
                heading = nh;
                found = true;
                break;
            }
            if (!found)
            {
                r.Tries++;
                r.DueAt = now + 4000;
                if (r.Tries > 8) { Notify("No bus can serve this stop right now."); Log("RIDE no spawn point stop=" + home.Id); EndRide(); }
                return;
            }
            r.Bus = SpawnBus(r.Line.VehicleModel, at, heading);
            if (r.Bus == null) { r.Tries++; r.DueAt = now + 4000; return; }
            r.Driver = SpawnPed(DriverModel, at + new Vector3(0f, 0f, 3f), heading);
            if (r.Driver == null) { r.Bus.Delete(); r.Bus = null; r.Tries++; r.DueAt = now + 4000; return; }
            r.Driver.SetIntoVehicle(r.Bus, VehicleSeat.Driver);
            r.Driver.BlockPermanentEvents = true;
            int seats = Seats(r.Bus);
            int riders = Rules.Poisson(rng, Rules.BoardingRate(Hour(), r.Line.Intercity) * .8, Math.Min(4, Math.Max(0, seats - 2)));
            for (int i = 0; i < riders; i++)
            {
                int seat = -1, start = rng.Next(Math.Max(1, seats));
                for (int k = 0; k < seats && seat < 0; k++) if (r.Bus.IsSeatFree((VehicleSeat)((start + k) % seats))) seat = (start + k) % seats;
                if (seat < 0) break;
                Ped p = SpawnRider(at + new Vector3(0f, 0f, 5f + i), heading, at.Y > 1500f);
                if (p == null) continue;
                Function.Call(Hash.SET_PED_INTO_VEHICLE, p, r.Bus, seat);
                if (!p.IsInVehicle(r.Bus)) { p.Delete(); continue; }
                r.Others.Add(p);
            }
            r.Blip = r.Bus.AddBlip();
            r.Blip.Sprite = BlipSprite.Bus;
            r.Blip.Color = BlipColor.Blue;
            r.Blip.Name = LineName(r.Line);
            r.Cur = r.Home;
            r.State = 1;
            r.StateAt = now;
            r.DriveIssuedAt = 0;
            Log("RIDE bus line=" + r.Line.Code + " stop=" + home.Id + " from=" + (int)Flat(at, g.Point) + "m riders=" + r.Others.Count + " seats=" + seats);
        }

        private void ReleaseRideBus(Ride r)
        {
            foreach (Ped p in r.Leaving) Release(p, true);
            r.Leaving.Clear();
            foreach (Ped p in r.Others)
                if (p != null && p.Exists()) { p.BlockPermanentEvents = false; p.MarkAsNoLongerNeeded(); }
            r.Others.Clear();
            if (r.Blip != null && r.Blip.Exists()) r.Blip.Delete();
            r.Blip = null;
            if (r.Bus != null && r.Bus.Exists())
            {
                if (r.Driver != null && r.Driver.Exists() && !r.Driver.IsDead && Same(r.Bus.Driver, r.Driver))
                {
                    SetDoors(r.Bus, false);
                    r.Driver.Task.CruiseWithVehicle(r.Bus, r.Line.Intercity ? 22f : 12f, (VehicleDrivingFlags)NormalDriving);
                    r.Driver.KeepTaskWhenMarkedAsNoLongerNeeded = true;
                }
                r.Bus.MarkAsNoLongerNeeded();
            }
            if (r.Driver != null && r.Driver.Exists()) r.Driver.MarkAsNoLongerNeeded();
            r.Bus = null;
            r.Driver = null;
        }

        private void EndRide()
        {
            Ride r = ride;
            ride = null;
            if (r == null) return;
            foreach (Ped p in r.StopWaiting) Release(p, true);
            r.StopWaiting.Clear();
            ReleaseRideBus(r);
        }

        private void SpawnStopRiders(Ride r, StopDef s, Geo g, int count)
        {
            float fx, fy;
            Rules.Dir(g.Serve, out fx, out fy);
            Vector3 along = new Vector3(fx, fy, 0f);
            float face = Rules.HeadingOf(-g.Away.X, -g.Away.Y);
            for (int i = 0; i < count; i++)
            {
                Vector3 at = s.Terminal
                    ? g.Shelter + new Vector3((float)(rng.NextDouble() * 10 - 5), (float)(rng.NextDouble() * 10 - 5), 0f)
                    : g.Shelter - g.Away * (.8f + (float)rng.NextDouble()) + along * (float)(rng.NextDouble() * 6 - 3);
                Ped p = SpawnRider(OnGround(at), face, s.Y > 1500f);
                if (p == null) continue;
                Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, p, "WORLD_HUMAN_STAND_IMPATIENT", 0, true);
                r.StopWaiting.Add(p);
            }
        }

        // =================================================================== HUD
        private string RideHud(int now)
        {
            Ride r = ride;
            string t = "~y~LS TRANSIT~s~  " + LineName(r.Line) + "~n~";
            switch (r.State)
            {
                case 0:
                    return t + "Next " + (r.Line.Intercity ? "coach" : "bus") + " around " + GameTimeIn((r.DueAt + 30000 - now) / MsPerMinute()) + "~n~" + FareText(r);
                case 1:
                    return t + "The bus is arriving: " + (r.Bus != null && r.Bus.Exists() ? (int)Flat(r.Bus.Position, Game.Player.Character.Position) + " m" : "...");
                case 2:
                    return t + "Bus at the stop, doors open~n~" + KeyName(actionKey) + " : board (" + r.Fare + " $)";
                case 3:
                    if (r.Bus == null || !r.Bus.Exists()) return "";
                    StopDef s = Rules.Stops[r.Line.Stops[r.Cur]];
                    Geo g = GeoOf(s, r.Bus.Position);
                    return t + (r.AtStop ? "At the stop~n~" : "Next stop: " + g.Name + " - " + (int)Flat(r.Bus.Position, g.Shelter) + " m~n~") +
                           (r.Requested ? "~y~STOP REQUESTED~s~" : KeyName(actionKey) + (r.AtStop ? " : get off" : " : request the stop"));
                default:
                    return "";
            }
        }
    }
}
