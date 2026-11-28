using System;
using System.Collections.Generic;
using System.Drawing;
using GTA;
using GTA.Math;
using GTA.Native;

namespace TransitLS
{
    // DRIVER: deadhead to the first stop, then the line in a loop. At each stop: stop beside the shelter (front door
    // level with it, shelter on the right), open the doors (action key), riders get off then on, close the doors, leave
    // on time (never early). Riders ring for their stop; a stop with nobody waiting and no bell can be passed.
    // Nothing is forced on the player: faults are recorded (comfort, punctuality, safety) and paid accordingly.
    public sealed partial class TransitScript
    {
        private sealed class Pax
        {
            public Ped Ped;
            public int Dest, Seat, Since;
        }

        private sealed class Duty
        {
            public LineDef Line;
            public int LineIndex;
            public Vehicle Bus;
            public bool MadePersistent;
            public float DoorLon, RightEdge;
            // service
            public bool InService, Serving, Spawned;
            public int Next, RunBase, Layover, ServeStartedAt;
            public int[] Sched;
            public Vector3 ServeFrom;
            public float MinDist = float.MaxValue;
            // doors
            public bool Doors, DoorFault;
            public int LastDoorPulse;
            // riders
            public readonly List<Pax> Onboard = new List<Pax>(), Boarding = new List<Pax>(), Leaving = new List<Pax>();
            public readonly List<Ped> Waiting = new List<Ped>();
            // driving
            public readonly Comfort Comfort = new Comfort();
            public Vector3 PrevVel, LastPos;
            public int PrevVelAt;
            public float Lon, Lat, PrevBody;
            public int LastCrash, OverSince, LastTicket, NextSpeedCheck, Limit = 48;
            public float Kmh;
            // bookkeeping
            public Blip Blip;
            public int BlipKey = -1, NextBlipMove;
            public int LastTick, DutyMs, LeftAt, EndConfirm;
            public double Meters;
            public int Runs, Served, OnTime, Early, Late, Missed, Boarded, Alighted, Incidents, Speeding, DoorFaults, Revenue;
            public string Notice = "";
            public int NoticeUntil;
        }

        private void StartDuty(Vehicle bus, int lineIndex, int now)
        {
            LineDef line = Rules.Lines[lineIndex];
            Duty d = new Duty { Line = line, LineIndex = lineIndex, Bus = bus, LastTick = now, LastPos = bus.Position, PrevBody = bus.BodyHealth };
            Vector3 mn, mx;
            bus.Model.GetDimensions(out mn, out mx);
            d.DoorLon = Math.Max(1f, mx.Y - 2f);
            d.RightEdge = Math.Max(.8f, mx.X);
            d.MadePersistent = !bus.IsPersistent;
            if (d.MadePersistent) bus.IsPersistent = true;   // the service bus must not be streamed away mid-shift
            duty = d;
            ClearFootBlips();
            AppDomain.CurrentDomain.SetData("TransitLS.OnDuty", true);
            StopDef first = Rules.Stops[line.Stops[0]];
            Notify("~y~LS Transit~s~ - shift start: ~b~" + LineName(line) + "~s~. Head to the terminus (" + GeoOf(first, bus.Position).Name +
                   ") and open the doors (" + KeyName(actionKey) + ") at the stop. " + KeyName(menuKey) + " : change line.");
            if (line.Intercity && !IsCoach(bus)) Notify("Coach line: a ~b~Dashound (coach)~s~ is the intended vehicle.");
            if (!line.Intercity && IsCoach(bus)) Notify("City line: an ~b~LS Transit~s~ bus is the intended vehicle.");
            Log("DUTY start line=" + line.Code + " model=" + bus.Model.Hash + " seats=" + Seats(bus) + " doorLon=" + d.DoorLon + " right=" + d.RightEdge);
        }

        private void DutyMenu(int now)
        {
            Duty d = duty;
            if (!d.InService)
            {
                // Still deadheading: pick the next line.
                Vehicle bus = d.Bus;
                int next = PreferredLine(bus, d.LineIndex);
                ReleaseRiders(d, false);
                if (d.Blip != null && d.Blip.Exists()) d.Blip.Delete();
                bool persistent = d.MadePersistent;
                duty = null;
                StartDuty(bus, next, now);
                duty.MadePersistent = persistent;
                duty.DutyMs = d.DutyMs;
                duty.Meters = d.Meters;
                return;
            }
            if (now < d.EndConfirm) { EndShift("end of shift", false); return; }
            d.EndConfirm = now + 4000;
            Say("Press " + KeyName(menuKey) + " again to end your shift (pay comes at the end).");
        }

        // =================================================================== tick
        private void DutyTick(Ped me, int now)
        {
            Duty d = duty;
            Vehicle bus = d.Bus;
            if (bus == null || !bus.Exists() || bus.IsDead) { EndShift("bus out of order", true); return; }
            if (me.IsDead) { EndShift("driver unfit to drive", false); return; }
            if (Game.IsMissionActive) { EndShift("mission", false); return; }
            bool driving = me.IsInVehicle(bus) && Same(bus.Driver, me);
            if (!driving)
            {
                if (d.LeftAt == 0) { d.LeftAt = now; Notify("You left your bus: get back behind the wheel within 90 s or your shift ends."); }
                else if (now - d.LeftAt > 90000) { EndShift("bus abandoned", false); return; }
            }
            else d.LeftAt = 0;
            int dt = now - d.LastTick;
            d.LastTick = now;
            if (dt > 0 && dt < 5000) d.DutyMs += dt;
            Vector3 pos = bus.Position;
            float step = Flat(pos, d.LastPos);
            if (step < 60f) d.Meters += step;
            d.LastPos = pos;
            if (driving)
            {
                RideQuality(d, bus, now);
                CrashCheck(d, bus, now);
                SpeedCheck(d, bus, now);
            }
            DoorsTick(d, bus, now);
            StopTick(d, bus, now);
        }

        private void StopTick(Duty d, Vehicle bus, int now)
        {
            int n = d.Line.Stops.Length;
            StopDef s = Rules.Stops[d.Line.Stops[d.Next % n]];
            Geo g = GeoOf(s, bus.Position);
            UpdateBlip(d, s, g, now);
            float dist = Flat(bus.Position, g.Shelter);
            if (dist < 150f)
                World.DrawMarker(MarkerType.Cylinder, g.Point - new Vector3(0f, 0f, .2f), Vector3.Zero, Vector3.Zero, new Vector3(4f, 4f, 1.2f),
                                 Color.FromArgb(70, 255, 196, 0), false, false, false, null, null, false);
            if (!d.Spawned && dist < 220f) SpawnWaiting(d, s, g);
            Fit fit = Rules.StopFit(bus.Position.X, bus.Position.Y, bus.Heading, d.DoorLon, d.RightEdge, g.Shelter.X, g.Shelter.Y, g.Serve, s.Terminal);
            if (!requireSide && fit != Fit.Far) fit = Fit.Ok;
            bool stopped = bus.Speed < .5f;
            if (d.Serving)
            {
                ServeTick(d, bus, now);
                if (Flat(bus.Position, d.ServeFrom) > 10f) Advance(d, now, true);
                return;
            }
            if (d.Doors && stopped && fit == Fit.Ok) { BeginStop(d, bus, now); return; }
            if (d.InService && d.Next > 0 && d.Next < n) PassCheck(d, dist, now);
            if (dist > 45f) return;
            switch (fit)
            {
                case Fit.Ok:
                    if (!d.Doors) Prompt(stopped ? KeyName(actionKey) + " : open the doors" : "Stop: front door level with the shelter.");
                    break;
                case Fit.LeftSide: Prompt("The shelter must be on your ~y~right~s~ (doors on the curb side)."); break;
                case Fit.WrongWay: Prompt("~r~Wrong way~s~ : this stop serves the other direction. Go around the block."); break;
                case Fit.Skewed: Prompt("Park parallel to the curb, alongside the shelter."); break;
                default: Prompt("Pull up to the shelter: front door level with it, on the right."); break;
            }
        }

        private void UpdateBlip(Duty d, StopDef s, Geo g, int now)
        {
            int key = d.Next + (d.InService ? 1000 : 0);
            if (d.BlipKey != key || d.Blip == null || !d.Blip.Exists())
            {
                if (d.Blip != null && d.Blip.Exists()) d.Blip.Delete();
                d.Blip = Blip.Create(g.Point);
                d.Blip.Sprite = s.Terminal ? BlipSprite.Bus : BlipSprite.Standard;
                d.Blip.Color = BlipColor.Yellow;
                d.Blip.ShowRoute = true;
                d.Blip.Name = (d.InService ? "Next stop: " : "Terminus: ") + g.Name;
                d.BlipKey = key;
                d.NextBlipMove = now + 1000;
            }
            else if (now >= d.NextBlipMove)
            {
                d.NextBlipMove = now + 1000;
                d.Blip.Position = g.Point;   // refined once the road nodes around the stop are loaded
            }
        }

        // =================================================================== at the stop
        private void BeginStop(Duty d, Vehicle bus, int now)
        {
            int n = d.Line.Stops.Length;
            d.Serving = true;
            d.ServeFrom = bus.Position;
            d.ServeStartedAt = now;
            if (!d.InService)
            {
                // First arrival at the terminus: the timetable starts, first departure in 45 s.
                d.InService = true;
                d.Next = 0;
                BuildTimetable(d);
                d.RunBase = now + 45000;
                Notify("~y~" + LineName(d.Line) + "~s~ : service begins. Run of " + Rules.Clock(d.Sched[n]) + " (" + n +
                       " stops). Scheduled departure in 0:45 - never leave early.");
            }
            int idx = d.Next;
            // Off first: everyone whose stop this is.
            for (int i = d.Onboard.Count - 1; i >= 0; i--)
            {
                Pax p = d.Onboard[i];
                if (p.Dest > idx) continue;
                d.Onboard.RemoveAt(i);
                if (p.Ped == null || !p.Ped.Exists()) continue;
                p.Ped.Task.LeaveVehicle(bus, LeaveVehicleFlags.None);
                p.Since = now;
                d.Leaving.Add(p);
            }
            if (idx == n) { FinishRun(d, now); idx = 0; d.Next = 0; }
            StartBoarding(d, bus, idx, now);
        }

        private void BuildTimetable(Duty d)
        {
            int n = d.Line.Stops.Length;
            float[] hops = new float[n];
            for (int i = 0; i < n; i++)
            {
                StopDef a = Rules.Stops[d.Line.Stops[i]], b = Rules.Stops[d.Line.Stops[(i + 1) % n]];
                hops[i] = Flat(new Vector3(a.X, a.Y, 0f), new Vector3(b.X, b.Y, 0f));
            }
            d.Sched = Rules.Timetable(hops, d.Line.Intercity);
            d.Layover = Rules.LayoverMs(d.Sched[n], d.Line.Intercity);
        }

        private void FinishRun(Duty d, int now)
        {
            int n = d.Line.Stops.Length;
            d.Runs++;
            career.Runs++;
            int nextBase = Math.Max(now + 30000, d.RunBase + d.Sched[n] + d.Layover);
            Notify("~g~Tour " + d.Runs + " complete~s~ - " + d.OnTime + "/" + d.Served + " on-time departures, comfort " + d.Comfort.Score +
                   ", " + d.Boarded + " riders. Layover at the terminus: next departure in " + Rules.Clock(nextBase - now) + ".");
            d.RunBase = nextBase;
            SaveCareer();
        }

        private void StartBoarding(Duty d, Vehicle bus, int idx, int now)
        {
            int n = d.Line.Stops.Length, seats = Seats(bus), cap = Math.Min(seats, maxOnboard);
            bool full = false;
            foreach (Ped w in d.Waiting)
            {
                if (w == null || !w.Exists() || w.IsDead) continue;
                int seat = d.Onboard.Count + d.Boarding.Count >= cap ? -1 : FreeSeat(d, bus, seats);
                if (seat < 0) { full = true; Release(w, true); continue; }
                w.Task.ClearAll();
                w.Task.EnterVehicle(bus, (VehicleSeat)seat, 25000, 1f, EnterVehicleFlags.None);
                d.Boarding.Add(new Pax { Ped = w, Seat = seat, Since = now, Dest = Rules.PickDestination(rng, idx, n) });
            }
            d.Waiting.Clear();
            if (full) Say("Bus full: some riders stay at the stop.");
        }

        private int FreeSeat(Duty d, Vehicle bus, int seats)
        {
            int start = seats > 0 ? rng.Next(seats) : 0;
            for (int k = 0; k < seats; k++)
            {
                int i = (start + k) % seats;
                if (!bus.IsSeatFree((VehicleSeat)i)) continue;
                bool taken = false;
                foreach (Pax p in d.Boarding) if (p.Seat == i) { taken = true; break; }
                if (!taken) return i;
            }
            return -1;
        }

        private void ServeTick(Duty d, Vehicle bus, int now)
        {
            for (int i = d.Leaving.Count - 1; i >= 0; i--)
            {
                Pax p = d.Leaving[i];
                if (p.Ped == null || !p.Ped.Exists() || p.Ped.IsDead) { d.Leaving.RemoveAt(i); continue; }
                if (!p.Ped.IsInVehicle(bus))
                {
                    if (rng.NextDouble() < .5) Speak(p.Ped, "GENERIC_THANKS");
                    Release(p.Ped, true);
                    d.Alighted++;
                    d.Leaving.RemoveAt(i);
                    continue;
                }
                if (now - p.Since > 15000 && bus.Speed < .5f) { p.Ped.Task.LeaveVehicle(bus, LeaveVehicleFlags.WarpOut); p.Since = now; }
            }
            for (int i = d.Boarding.Count - 1; i >= 0; i--)
            {
                Pax p = d.Boarding[i];
                if (p.Ped == null || !p.Ped.Exists() || p.Ped.IsDead) { d.Boarding.RemoveAt(i); continue; }
                if (p.Ped.IsInVehicle(bus))
                {
                    d.Boarding.RemoveAt(i);
                    d.Onboard.Add(p);
                    d.Boarded++;
                    d.Revenue += Rules.FareDollars(d.Line.Intercity ? fareCoach : fareUrban);
                    career.Passengers++;
                    continue;
                }
                if (now - p.Since > 25000)
                {
                    // Stuck at the door: a rider standing beside it takes the seat, anyone else gives up.
                    if (Flat(p.Ped.Position, bus.Position) < 7f && bus.IsSeatFree((VehicleSeat)p.Seat))
                        Function.Call(Hash.SET_PED_INTO_VEHICLE, p.Ped, bus, p.Seat);
                    else { Release(p.Ped, true); d.Boarding.RemoveAt(i); }
                }
            }
        }

        // Leaving a stop (served == true) or passing one nobody needed: the departure time is checked against the timetable.
        private void Advance(Duty d, int now, bool served)
        {
            int idx = d.Next;
            d.Serving = false;
            int dev = now - (d.RunBase + d.Sched[idx]);
            Punctuality p = Rules.Classify(dev);
            d.Served++;
            career.Stops++;
            if (p == Punctuality.OnTime) { d.OnTime++; career.OnTime++; }
            else if (p == Punctuality.Early) { d.Early++; Notice(d, now, "Early departure by " + Rules.Clock(-dev) + " : a bus never leaves before its time."); }
            else d.Late++;
            if (served)
            {
                foreach (Pax b in d.Boarding)
                {
                    if (b.Ped == null || !b.Ped.Exists()) continue;
                    if (b.Ped.IsInVehicle(d.Bus)) { d.Onboard.Add(b); d.Boarded++; career.Passengers++; }
                    else Release(b.Ped, true);   // left behind at the stop
                }
                d.Boarding.Clear();
                foreach (Pax l in d.Leaving)
                {
                    if (l.Ped == null || !l.Ped.Exists()) continue;
                    if (l.Ped.IsInVehicle(d.Bus))
                    {
                        l.Dest = idx + 1;
                        d.Onboard.Add(l);
                        d.Comfort.Penalty(3);
                        Say("A rider: \"Hey, I was getting off!\"");
                    }
                    else { Release(l.Ped, true); d.Alighted++; }
                }
                d.Leaving.Clear();
            }
            foreach (Ped w in d.Waiting) Release(w, true);
            d.Waiting.Clear();
            d.Next = idx + 1;
            d.Spawned = false;
            d.MinDist = float.MaxValue;
        }

        private void PassCheck(Duty d, float dist, int now)
        {
            if (dist < d.MinDist) d.MinDist = dist;
            if (d.MinDist > 35f || dist < d.MinDist + 30f) return;
            int idx = d.Next;
            bool bell = false;
            foreach (Pax p in d.Onboard) if (p.Dest == idx) { bell = true; break; }
            int waiting = 0;
            foreach (Ped w in d.Waiting) if (w != null && w.Exists() && !w.IsDead) waiting++;
            if (bell || waiting > 0)
            {
                d.Missed++;
                d.Comfort.Penalty(8);
                Notice(d, now, "~r~Missed stop~s~ : " + (bell ? "a rider had rung the bell" : waiting + " rider(s) waiting") + ".");
                foreach (Pax p in d.Onboard) if (p.Dest == idx) p.Dest = idx + 1;
                foreach (Ped w in d.Waiting) Release(w, true);
                d.Waiting.Clear();
                d.Next = idx + 1;
                d.Spawned = false;
                d.MinDist = float.MaxValue;
                return;
            }
            Advance(d, now, false);   // nobody to pick up or set down: passing it is allowed
        }

        private void SpawnWaiting(Duty d, StopDef s, Geo g)
        {
            d.Spawned = true;
            int count = Rules.Poisson(rng, Rules.BoardingRate(Hour(), d.Line.Intercity) * (s.Terminal ? 1.6 : 1.0), maxWaiting);
            if (count == 0) return;
            float fx, fy;
            Rules.Dir(g.Serve, out fx, out fy);
            Vector3 along = new Vector3(fx, fy, 0f);
            float face = Rules.HeadingOf(-g.Away.X, -g.Away.Y);
            bool country = s.Y > 1500f;
            string[] scen = { "WORLD_HUMAN_STAND_IMPATIENT", "WORLD_HUMAN_STAND_MOBILE", "WORLD_HUMAN_HANG_OUT_STREET" };
            for (int i = 0; i < count; i++)
            {
                Vector3 at = s.Terminal
                    ? g.Shelter + new Vector3((float)(rng.NextDouble() * 10 - 5), (float)(rng.NextDouble() * 10 - 5), 0f)
                    : g.Shelter - g.Away * (.8f + (float)rng.NextDouble()) + along * (float)(rng.NextDouble() * 6 - 3);
                Ped p = SpawnRider(OnGround(at), face, country);
                if (p == null) continue;
                Function.Call(Hash.TASK_START_SCENARIO_IN_PLACE, p, scen[rng.Next(scen.Length)], 0, true);
                d.Waiting.Add(p);
            }
        }

        // =================================================================== doors
        private void ToggleDoors(int now)
        {
            Duty d = duty;
            Vehicle bus = d.Bus;
            d.Doors = !d.Doors;
            if (d.Doors)
            {
                d.DoorFault = false;
                d.LastDoorPulse = now;
                SetDoors(bus, true);
                if (bus.Speed > 2f) { DoorFault(d, now); return; }
                // Doors open only at a stop (or at the depot): anywhere else riders could step into traffic.
                int n = d.Line.Stops.Length;
                StopDef s = Rules.Stops[d.Line.Stops[d.Next % n]];
                StopDef dep = Rules.Stops[Rules.DepotId];
                float r = s.Terminal ? Rules.TerminalRadius : 45f;
                if (Flat(bus.Position, GeoOf(s, bus.Position).Shelter) > r && Flat(bus.Position, new Vector3(dep.X, dep.Y, dep.Z)) > Rules.TerminalRadius)
                {
                    d.DoorFaults++;
                    d.Comfort.Penalty(3);
                    Notice(d, now, "~o~Doors open away from a stop~s~ : safety fault.");
                }
            }
            else SetDoors(bus, false);
        }

        private void DoorsTick(Duty d, Vehicle bus, int now)
        {
            if (!d.Doors) return;
            if (now - d.LastDoorPulse > 1500) { d.LastDoorPulse = now; SetDoors(bus, true); }   // riders' own door handling closes them
            if (!d.DoorFault && bus.Speed > 2f) DoorFault(d, now);
        }

        private void DoorFault(Duty d, int now)
        {
            d.DoorFault = true;
            d.DoorFaults++;
            d.Comfort.Penalty(5);
            Notice(d, now, "~r~Doors open while moving~s~ : safety fault.");
        }

        // =================================================================== driving quality
        private void RideQuality(Duty d, Vehicle bus, int now)
        {
            Vector3 vel = bus.Velocity;
            int dtMs = now - d.PrevVelAt;
            if (d.PrevVelAt == 0 || dtMs <= 0 || dtMs > 500) { d.PrevVel = vel; d.PrevVelAt = now; return; }
            if (dtMs < 50) return;
            float dts = dtMs / 1000f;
            Vector3 a = (vel - d.PrevVel) * (1f / dts);
            d.PrevVel = vel;
            d.PrevVelAt = now;
            float k = dts / (.35f + dts);   // ~0.35 s smoothing: what a standing passenger feels, not physics jitter
            d.Lon += (Vector3.Dot(a, bus.ForwardVector) - d.Lon) * k;
            d.Lat += (Vector3.Dot(a, bus.RightVector) - d.Lat) * k;
            Jolt j = d.Comfort.Feed(d.Lon, d.Lat, now, d.Onboard.Count > 0);
            if (j == Jolt.None) return;
            string[] lines = j == Jolt.Brake
                ? new[] { "\"Easy on the brakes!\"", "\"Whoa, I almost fell!\"" }
                : j == Jolt.Accel ? new[] { "\"This is not a race!\"", "\"Hey, take it easy pulling away!\"" }
                : new[] { "\"The turn, driver!\"", "\"We can barely stand in here!\"" };
            Say("A rider: " + lines[rng.Next(lines.Length)]);
            Pax who = d.Onboard[rng.Next(d.Onboard.Count)];
            Speak(who.Ped, "GENERIC_CURSE_MED");
        }

        private void CrashCheck(Duty d, Vehicle bus, int now)
        {
            float body = bus.BodyHealth;
            if (d.PrevBody - body > 8f && now - d.LastCrash > 4000)
            {
                d.LastCrash = now;
                d.Incidents++;
                career.Incidents++;
                d.Comfort.Penalty(10);
                Notice(d, now, "~r~Accident~s~ : incident report to hand in at the depot.");
            }
            d.PrevBody = body;
        }

        // Same limits as the LIMITE sign (HumanTrafficAI), and a bus never above 55 mph (CVC 22406).
        private void SpeedCheck(Duty d, Vehicle bus, int now)
        {
            if (now < d.NextSpeedCheck) return;
            d.NextSpeedCheck = now + 500;
            d.Limit = Rules.BusLimitKmh(World.GetStreetName(bus.Position));
            d.Kmh = bus.Speed * 3.6f;
            if (d.Kmh <= d.Limit + 8) { d.OverSince = 0; return; }
            if (d.OverSince == 0) { d.OverSince = now; return; }
            if (now - d.OverSince < 4000 || now - d.LastTicket < 20000) return;
            d.LastTicket = now;
            d.Speeding++;
            d.Comfort.Penalty(2);
            Notice(d, now, "~r~Speeding~s~ : " + (int)d.Kmh + " km/h, bus limited to " + d.Limit + ".");
        }

        private static void Notice(Duty d, int now, string text)
        {
            d.Notice = text;
            d.NoticeUntil = now + 6000;
            Say(text);
        }

        // =================================================================== end of shift
        private void ReleaseRiders(Duty d, bool getOff)
        {
            foreach (Ped w in d.Waiting) Release(w, true);
            d.Waiting.Clear();
            foreach (Pax b in d.Boarding) if (b.Ped != null && b.Ped.Exists()) { if (!b.Ped.IsInVehicle()) Release(b.Ped, true); else d.Onboard.Add(b); }
            d.Boarding.Clear();
            d.Onboard.AddRange(d.Leaving);
            d.Leaving.Clear();
            bool stopped = d.Bus != null && d.Bus.Exists() && d.Bus.Speed < 1f;
            foreach (Pax p in d.Onboard)
            {
                if (p.Ped == null || !p.Ped.Exists()) continue;
                if (getOff && stopped && p.Ped.IsInVehicle(d.Bus)) { p.Ped.Task.LeaveVehicle(d.Bus, LeaveVehicleFlags.None); p.Ped.KeepTaskWhenMarkedAsNoLongerNeeded = true; }
                p.Ped.BlockPermanentEvents = false;
                p.Ped.MarkAsNoLongerNeeded();
            }
            d.Onboard.Clear();
        }

        private void EndShift(string reason, bool busLost)
        {
            Duty d = duty;
            duty = null;
            AppDomain.CurrentDomain.SetData("TransitLS.OnDuty", false);
            if (d == null) return;
            if (d.Blip != null && d.Blip.Exists()) d.Blip.Delete();
            ReleaseRiders(d, !busLost);
            if (d.Bus != null && d.Bus.Exists())
            {
                if (d.Doors && d.Bus.Speed < 1f) SetDoors(d.Bus, false);
                if (d.MadePersistent) d.Bus.IsPersistent = false;
            }
            double gameMinutes = d.DutyMs / (double)MsPerMinute();
            double punctual = d.Served > 0 ? d.OnTime / (double)d.Served : 0;
            int bonus;
            int pay = Rules.ShiftPay(gameMinutes, wage, punctual, d.Comfort.Score, out bonus);
            if (pay > 0) Game.Player.Money += pay;
            int stars = Rules.Stars(d.Comfort.Score, punctual);
            career.Shifts++;
            career.Earned += pay;
            career.Km += d.Meters / 1000.0;
            if (d.Served > 0) { career.StarsSum += stars; career.Rated++; }
            SaveCareer();
            int h = (int)(gameMinutes / 60), m = (int)(gameMinutes % 60);
            Notify("~y~LS Transit~s~ - end of shift (" + reason + "). " + h + " h " + m.ToString("00", Inv) + " on duty, " + d.Runs + " run(s), " +
                   (d.Meters / 1000.0).ToString("0.0", Inv) + " km, " + d.Boarded + " riders (revenue " + d.Revenue + " $).");
            Notify("Punctuality " + (int)Math.Round(punctual * 100) + " % (" + d.Early + " early, " + d.Late + " late, " + d.Missed + " missed stop(s)), comfort " +
                   d.Comfort.Score + ", " + d.Incidents + " accident(s), " + d.Speeding + " speeding, " + d.DoorFaults + " door fault(s). Rating " + (d.Served > 0 ? stars + "/5" : "-") +
                   ". ~g~Pay " + pay + " $~s~" + (bonus > 0 ? " (including bonus " + bonus + " $)" : "") + ".");
            Log("DUTY end reason=" + reason + " line=" + d.Line.Code + " min=" + gameMinutes.ToString("0", Inv) + " runs=" + d.Runs + " served=" + d.Served +
                " ontime=" + d.OnTime + " early=" + d.Early + " late=" + d.Late + " missed=" + d.Missed + " boarded=" + d.Boarded + " comfort=" + d.Comfort.Score +
                " incidents=" + d.Incidents + " pay=" + pay);
        }

        // =================================================================== HUD
        private string DutyHud(int now)
        {
            Duty d = duty;
            if (d.Bus == null || !d.Bus.Exists()) return "";
            int n = d.Line.Stops.Length;
            StopDef s = Rules.Stops[d.Line.Stops[d.Next % n]];
            Geo g = GeoOf(s, d.Bus.Position);
            int dist = (int)Flat(d.Bus.Position, g.Shelter);
            string t = "~y~LS TRANSIT~s~  " + LineName(d.Line) + "~n~";
            if (!d.InService) t += "Deadheading to the terminus: " + g.Name + " (" + dist + " m)~n~";
            else
            {
                int dep = d.RunBase + d.Sched[d.Next] - now;
                if (d.Serving)
                {
                    int busy = d.Leaving.Count + d.Boarding.Count;
                    t += (d.Next == 0 ? "Terminus " : "Stop ") + g.Name + "~n~";
                    t += busy > 0 ? "Rider exchange: " + d.Leaving.Count + " getting off, " + d.Boarding.Count + " boarding~n~"
                                  : (dep > 0 ? "~b~Departing in " + Rules.Clock(dep) + "~s~ - " : "~g~Ready~s~ - ") + KeyName(actionKey) + " : close the doors~n~";
                }
                else
                {
                    t += "Next stop (" + (d.Next == n ? "terminus" : (d.Next + 1) + "/" + n) + ") : " + g.Name + " - " + dist + " m~n~";
                    t += "Schedule: " + (dep >= 0 ? "departure due in " + Rules.Clock(dep) : "~o~late " + Rules.Clock(-dep) + "~s~") + "~n~";
                }
            }
            bool bell = false;
            foreach (Pax p in d.Onboard) if (p.Dest == d.Next) { bell = true; break; }
            int waiting = 0;
            foreach (Ped w in d.Waiting) if (w != null && w.Exists() && !w.IsDead) waiting++;
            t += "On board " + d.Onboard.Count + "/" + Math.Min(Seats(d.Bus), maxOnboard) + (bell ? "  ~y~STOP REQUESTED~s~" : "") + (waiting > 0 ? "  " + waiting + " waiting" : "") + "~n~";
            t += "Comfort " + d.Comfort.Score + "  Punctuality " + (d.Served > 0 ? (int)Math.Round(100.0 * d.OnTime / d.Served) + "%" : "-") +
                 "  " + (int)d.Kmh + "/" + d.Limit + " km/h";
            if (now < d.NoticeUntil) t += "~n~" + d.Notice;
            return t;
        }
    }
}
