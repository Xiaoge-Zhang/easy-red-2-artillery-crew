using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ER2Artillery
{
    // One entry per physical gun. Retain the original crew definition after the
    // last soldier dies. No vehicle prefab is spawned or modified by this module.
    internal sealed class Deployment
    {
        private sealed class Battery
        {
            internal Vehicle Gun;
            internal int Id;
            internal string Faction, Label;
            internal Squad Crew;
            internal CrewTemplate Template;
            internal SpawnManager Source;
            internal float Ready, CheckEmptyAfter;
            internal bool ObservedCrew, ReplacementPending;
            internal int Request;
        }

        // Keep a definition independent of the live soldiers and the spawner.
        // CustomSquad stores kit on each member. Its base IDs can describe an
        // unrelated default fireteam, even when the faction is correct.
        private sealed class CrewTemplate
        {
            internal string Name, Code;
            internal string[] Loadouts;
            private CustomSquad custom;
            internal int Count => custom != null ? custom.CountLoadouts() : Loadouts.Length;
            internal SquadData Create() => custom != null ? custom.Duplicate()
                : new SquadData(Name, Loadouts) { squadCode_id = Code };

            internal static CrewTemplate FromMission(SpawnManager source, Vehicle gun)
            {
                var data = source.GetSquadData(gun);
                var definition = data?.TryCast<CustomSquad>();
                if (definition == null && source.UsesCustomSquad()) definition = source.custom_squad;
                if (definition != null)
                {
                    if (definition.CountLoadouts() == 0) return null;
                    return new CrewTemplate { custom = definition.Duplicate() };
                }
                var ids = data?.GetLoadoutIDs();
                if (ids == null || ids.Length == 0) return null;
                var copy = new string[ids.Length];
                for (int i = 0; i < ids.Length; ++i) copy[i] = ids[i];
                return new CrewTemplate { Name = data.squadName, Code = data.squadCode_id, Loadouts = copy };
            }
        }

        private readonly Dictionary<int, Battery> guns = new();
        private readonly List<Battery> visible = new();
        private readonly List<int> remove = new();
        private float scanAt, busyUntil, redeployUntil;
        private int session, selection;
        private readonly DeploymentList list = new();
        private readonly List<DeploymentList.Entry> entries = new();
        private bool showList;
        private Battery requested, joining;
        private int requestedSeat;
        private GameObject redeploySource, redeployCopy;
        private Button redeployButton;
        private UnityAction redeployClick;
        private Soldier redeployPlayer;
        private bool redeployQueued;
        private static float Now => Time.realtimeSinceStartup;

        internal void Reset(bool sameBattle = false)
        {
            session++;
            // Respawning can pass through Unknown before the player's
            // faction returns. Discard stale UI requests, not the gun records.
            if (!sameBattle) guns.Clear();
            visible.Clear(); remove.Clear();
            joining = requested = null;
            scanAt = busyUntil = redeployUntil = 0;
            showList = false;
            ClearRedeploy();
            entries.Clear();
            list.Reset();
        }

        private static bool Survives(Vehicle gun)
        {
            if (!gun || gun.vehicleDisabled || gun.IsDisabled()) return false;
            var info = gun.LuaVehicle;
            return info == null || !info.isDestroyed();
        }

        private static bool Intact(Vehicle gun) => Survives(gun) && gun.gameObject.activeInHierarchy;

        // A launcher can share a vehicle with a driver, hull MG or conventional
        // gun. A ship can have several independent gun crews. Only offer a
        // verified firing station on these mounts, even on a scripted vehicle.
        private static bool NeedsGunner(string id) => WeaponSupport.IsNaval(id) || WeaponSupport.IsRocket(id);

        private static bool GunStation(string id, Seats seat) =>
            seat != null && seat.connectedTurret && !seat.connectedTurret.isAA &&
            WeaponSupport.IsStation(id, seat.connectedTurret.TryCast<TurretGun>());

        private static bool EligibleGun(Vehicle gun)
        {
            if (!gun || !WeaponSupport.IsSupported(gun.name_id) || gun.IsAA()) return false;
            if (!NeedsGunner(gun.name_id)) return true;
            var seats = gun.seats;
            if (seats == null) return false;
            foreach (var seat in seats)
                if (GunStation(gun.name_id, seat)) return true;
            return false;
        }

        private static bool Friendly(string faction, string other) =>
            !string.IsNullOrEmpty(other) && (faction == other || ResourcesManager.IsSameFaction(faction, other));

        private static bool Living(Soldier s) => s && !s.IsDead && !s.HasSurrended();

        private static bool Unassigned(string team) => string.IsNullOrEmpty(team) ||
            team == Soldier.CivilianFaction || team == Soldier.UnknownFaction || ResourcesManager.IsUnknown(team);

        private static bool FriendlySeats(Vehicle gun, string faction)
        {
            var seats = gun.seats;
            if (seats == null) return false;
            bool found = false;
            foreach (var station in seats)
            {
                var man = station?.unitSet;
                if (!Living(man)) continue;
                if (!Friendly(faction, man.faction)) return false;
                found = true;
            }
            return found;
        }

        // Select a crew member actually on the gun first. A surviving crew member
        // who stepped off the gun is preferable to a duplicate replacement crew.
        private static Soldier FindMember(Battery entry, out int seat, out bool occupied, int wantedSeat = -1)
        {
            seat = -1;
            occupied = false;
            var gun = entry.Gun;
            var seats = gun.seats;
            bool gunnerOnly = NeedsGunner(entry.Label);
            Soldier selected = null;
            var primary = gun.MainTurretSeat;
            int best = -1;
            if (seats != null)
            {
                for (int i = 0; i < seats.Length; i++)
                {
                    var station = seats[i];
                    var man = station?.unitSet;
                    if (!Living(man)) continue;
                    occupied = true;
                    if (!Friendly(entry.Faction, man.faction)) return null;
                    if (!man.IsAlive || man.IsInjured || !man.IsAI()) continue;
                    if (wantedSeat >= 0 && i != wantedSeat) continue;
                    if (gunnerOnly && !GunStation(entry.Label, station)) continue;
                    int rank = station.connectedTurret && !station.connectedTurret.isAA
                        ? (primary != null && station.Pointer == primary.Pointer ? 2 : 1) : 0;
                    if (rank > best) { selected = man; seat = i; best = rank; }
                }
            }
            if (selected || occupied) return selected;
            if (entry.Crew?.WasCollected == true) entry.Crew = null;
            var members = entry.Crew?.units;
            if (members == null) return null;
            for (int i = 0; i < members.Count; i++)
            {
                var man = members[i];
                if (!Living(man)) continue;
                occupied = true;
                if (!man.IsAlive || man.IsInjured || !man.IsAI() || !Friendly(entry.Faction, man.faction)) continue;
                if (!gunnerOnly && !man.GetCurrentVehicle()) return man;
            }
            return null;
        }

        private static CrewTemplate Snapshot(Squad squad, Vehicle gun, string faction)
        {
            var units = squad?.units;
            var ids = new List<string>();
            for (int i = 0; units != null && i < units.Count && ids.Count < gun.seats.Length; i++)
            {
                var unit = units[i];
                if (unit && !string.IsNullOrWhiteSpace(unit.loadoutNameId)) ids.Add(unit.loadoutNameId);
            }
            if (ids.Count == 0)
                foreach (var seat in gun.seats)
                {
                    var unit = seat?.unitSet;
                    if (Living(unit) && Friendly(faction, unit.faction) &&
                        !string.IsNullOrWhiteSpace(unit.loadoutNameId)) ids.Add(unit.loadoutNameId);
                }
            if (ids.Count == 0) return null;
            return new CrewTemplate { Name = squad?.squadName ?? "Artillery Crew",
                Code = squad?.squadCode, Loadouts = ids.ToArray() };
        }

        private void Observe(Vehicle gun, string faction, SpawnManager source)
        {
            if (!EligibleGun(gun) || !Intact(gun)) return;
            int key = gun.GetInstanceID();
            var squad = gun.GetSquadInside();
            bool known = guns.TryGetValue(key, out var row) && row.Gun == gun;
            if (known && !Friendly(faction, row.Faction)) return;
            var team = gun.GetVehicleFaction();
            bool friendly = Friendly(faction, team);
            // A seat can be populated before the game has attached the squad.
            // An empty neutral gun on its own is never evidence of ownership.
            bool crewHere = (friendly && squad != null && squad.HasAliveMembers()) ||
                ((friendly || Unassigned(team)) && FriendlySeats(gun, faction));
            if (!known)
            {
                // Never offer an unassigned prop, a captured enemy gun, or a
                // vehicle that has no mission crew or matching mission spawner.
                if (!source && !crewHere) return;
                if (source && !Friendly(faction, source.GetFaction())) return;
                row = new Battery { Gun = gun, Id = key, Faction = faction, Label = gun.name_id };
                guns[key] = row;
                Plugin.Info($"Battery found: {row.Label} #{key}, {faction}");
                if (NeedsGunner(row.Label))
                    Plugin.Info($"Battery #{key} at discovery: seats={gun.seats.Length}, locked={gun.IsLocked()}, crew present={crewHere}.");
            }
            if (source && !row.Source && Friendly(faction, source.GetFaction()))
            {
                var template = CrewTemplate.FromMission(source, gun);
                row.Source = source;
                // Mission setup can register an empty gun a few frames before
                // its own crew boards. Allow that crew the first opportunity.
                row.CheckEmptyAfter = Now + 4f;
                row.Faction = source.GetFaction();
                row.Template = template ?? row.Template;
            }
            if (!crewHere) return;
            bool original = !row.ObservedCrew;
            if (squad != null && (original || row.Crew == null || row.Crew.WasCollected || !row.Crew.HasAliveMembers()))
                row.Crew = squad;
            if (row.Template == null || (!row.Source && (original ||
                (squad != null && row.Crew?.Pointer == squad.Pointer && squad.units?.Count > row.Template.Count))))
                row.Template = Snapshot(squad, gun, faction) ?? row.Template;
            if (original) LogKits(row, squad, "Original");
            row.ObservedCrew = true;
            row.Ready = 0;
        }

        private static void LogKits(Battery row, Squad squad, string stage)
        {
            try
            {
                var units = squad?.units;
                for (int i = 0; units != null && i < units.Count; i++)
                {
                    var unit = units[i];
                    if (!unit) continue;
                    Plugin.Info($"{stage} crew #{row.Id} [{i}] {unit.faction}, {unit.loadoutNameId}, " +
                        $"{unit.uniform_ref?.item_id}, {unit.vest_ref?.item_id}, {unit.headgear_ref?.item_id}");
                }
            }
            catch (Exception e) { Plugin.Report("Crew kit diagnostics", e); }
        }

        private void Scan(BattleManager battle, string faction)
        {
            // Some scripted battles create a crewed gun without a SpawnManager.
            // Cache the soldiers' actual loadouts while the crew is still alive.
            var vehicles = Vehicle.allVehicles;
            if (vehicles != null)
                for (int i = 0; i < vehicles.Count; i++)
                    try { Observe(vehicles[i], faction, null); }
                    catch (Exception e) { Plugin.Report("Battery observation", e); }
            if (battle.phases != null && battle.currentPhaseNum >= 0 && battle.currentPhaseNum < battle.phases.Length)
            {
                var spawns = battle.currentPhase?.GetSpawns(faction);
                if (spawns != null)
                for (int i = 0; i < spawns.Length; i++)
                {
                    var spawn = spawns[i];
                    if (!spawn || spawn.spawnOnVehicle == null) continue;
                    try
                    {
                        var assigned = spawn.spawnOnVehicle;
                        for (int n = 0; n < assigned.Length; n++)
                            if (assigned[n]) Observe(assigned[n].GetSpawnedVehicle(), faction, spawn);
                    }
                    catch (Exception e) { Plugin.Report("Crew definition", e); }
                }
            }
            visible.Clear(); remove.Clear();
            foreach (var pair in guns)
            {
                var row = pair.Value;
                if (!Survives(row.Gun)) { remove.Add(pair.Key); continue; }
                if (!row.Gun.gameObject.activeInHierarchy || !Friendly(faction, row.Faction)) continue;
                // If the original crew was wiped before our first scan, an
                // explicit friendly mission assignment can still provide the kit.
                bool missionCrew = row.Source && row.Template != null && Now >= row.CheckEmptyAfter
                                && Friendly(row.Faction, row.Source.GetFaction());
                if ((row.ObservedCrew || missionCrew) && CanOffer(row)) visible.Add(row);
            }
            foreach (var key in remove) { guns.Remove(key); Plugin.Info($"Battery #{key} no longer available."); }
            entries.Clear();
            if (!showList) return;
            var counts = new Dictionary<string, int>();
            foreach (var row in visible)
            {
                counts.TryGetValue(row.Label, out int n);
                counts[row.Label] = ++n;
                bool staffed = FindMember(row, out int gunnerSeat, out _);
                string number = n > 1 ? " #" + n : "";
                if (NeedsGunner(row.Label))
                {
                    // One battery and one replacement request per hull. Each
                    // available ship turret has its own live takeover button.
                    bool naval = WeaponSupport.IsNaval(row.Label);
                    string label = MountLabel(row.Label) + number;
                    if (!staffed) AddEntry(row, "Re-crew  " + label, false);
                    else if (naval && WeaponSupport.IsSalvo(row.Label) && row.Gun.seats.Length > 1)
                    {
                        for (int i = 0; i < row.Gun.seats.Length; i++)
                            if (FindMember(row, out _, out _, i))
                                AddEntry(row, label + "  Turret " + (i + 1), true, i);
                    }
                    else AddEntry(row, label, true, gunnerSeat);
                    continue;
                }
                string kind = RoundCamera.IsSpgId(row.Label) ? "SPG" :
                              RoundCamera.IsMortarId(row.Label) ? "Mortar" : "Artillery";
                // Keep the native icon and the actual weapon name visible even
                // when several examples of one gun share the same spawn list.
                string name = row.Label.StartsWith(kind, StringComparison.OrdinalIgnoreCase)
                            ? row.Label : kind + "  " + row.Label;
                AddEntry(row, (staffed ? name : "Re-crew  " + row.Label) + number, staffed);
            }
        }

        private static string MountLabel(string id) => id.Trim().ToUpperInvariant() switch
        {
            "BATTLESHIP USA 1" => "Battleship 203 mm",
            "BATTLESHIP GUN VARIANT" => "Naval gun 203 mm",
            "TBTSK 150MM" => "Coastal gun 150 mm",
            "WC 51 DODGE CARGO ROCKETS" => "Rockets  WC 51 Dodge",
            "M-13_LAUNCHER" => "Rockets  M-13",
            _ => (WeaponSupport.IsNaval(id) ? "Naval gun  " : "Rockets  ") + id
        };

        private void AddEntry(Battery row, string label, bool staffed, int seat = -1)
        {
            entries.Add(new DeploymentList.Entry
            {
                Id = row.Id, Gun = row.Gun, Label = label, Seat = seat,
                Ready = staffed || (row.Gun.IsEmpty() && Now >= row.Ready),
                Click = () => { requested = row; requestedSeat = seat; }
            });
        }

        private static bool CanOffer(Battery row)
        {
            if (!Intact(row.Gun) || row.Gun.IsLocked() || !Friendly(BattleManager.PlayerFaction, row.Faction)) return false;
            // Captures can change the owner's faction before seat references
            // update. ER2 reports Civilian when the last occupant leaves an
            // intact mission gun. Unassigned props never enter the registry.
            string team = row.Gun.GetVehicleFaction();
            if (!Unassigned(team) && !Friendly(row.Faction, team)) return false;
            if (NeedsGunner(row.Label) && !EligibleGun(row.Gun)) return false;
            if (FindMember(row, out _, out bool occupied)) return true;
            if (occupied || row.ReplacementPending || row.Template == null) return false;
            // Avoid placing a surplus replacement soldier in open water or
            // next to a full launcher when a custom squad exceeds capacity.
            if (NeedsGunner(row.Label) && row.Template.Count > row.Gun.seats.Length) return false;
            return true;
        }

        private static bool DeploymentOpen() =>
            !RespawnPanel.IsFactionSelectionOpen && !RespawnPanel.InRespawningView &&
            (PlayerGUI.IsSelectingSquad() || (RespawnPanel.GUIenabled && RespawnPanel.instance &&
            RespawnPanel.instance.spawnPanel && RespawnPanel.instance.spawnPanel.gameObject.activeInHierarchy));

        internal void Tick(BattleManager battle, string faction)
        {
            if (UpdateRedeploy()) return;
            if (Plugin.Paused || string.IsNullOrWhiteSpace(faction) || faction == Soldier.CivilianFaction || ResourcesManager.IsUnknown(faction))
            { CloseList(); return; }
            if (redeployUntil > Now && PlayerGUI.IsSelectingSquad() && PlayerGUI.instance)
            {
                redeployUntil = 0;
                PlayerGUI.instance.RespawnNewSquad();
                return;
            }
            if (RespawnPanel.GUIenabled) redeployUntil = 0;
            bool open = DeploymentOpen();
            if (!open) CloseList();
            if (open && !showList) { showList = true; scanAt = 0; }
            if (Now >= scanAt)
            {
                scanAt = Now + (open ? .45f : 1.25f);
                Scan(battle, faction);
            }
            if (!open) return;
            if (joining != null)
            {
                var row = joining;
                if (Now >= busyUntil || !Intact(row.Gun) || row.Gun.IsLocked() ||
                    !Friendly(faction, row.Faction))
                { joining = null; busyUntil = 0; }
                else if (FindMember(row, out int seat, out _) is Soldier member && member && CanOffer(row))
                {
                    joining = null;
                    Join(row, member, seat);
                }
            }
            if (requested != null)
            {
                var choice = requested; requested = null;
                if (Now >= busyUntil && visible.Contains(choice) && CanOffer(choice))
                {
                    ++selection;
                    Choose(battle, choice, requestedSeat);
                }
            }
            list.Update(entries, Now < busyUntil);
        }

        private void CloseList()
        {
            if (!showList) return;
            showList = false;
            ++selection;
            busyUntil = 0;
            requested = joining = null;
            entries.Clear();
            list.Reset();
        }

        private void Join(Battery row, Soldier member, int seat)
        {
            if (!Intact(row.Gun) || row.Gun.IsLocked() || !Living(member) || !Friendly(row.Faction, member.faction)) return;
            busyUntil = Now + 8;
            int token = session, choice = selection;
            Action fail = () =>
            {
                if (session != token || selection != choice) return;
                busyUntil = 0;
                Plugin.Notify("Crew no longer available");
                Plugin.Info("Game declined crew selection for " + row.Label);
            };
            Plugin.Info($"Joining {row.Label} #{row.Id}, seat {seat}");
            if (seat >= 0) FireGuard.Watch(member, row.Gun);
            SquadSoldierLabel.BeginSpawnOnUnit(member, fail, null, seat >= 0 ? row.Gun : null, seat);
        }

        private void Choose(BattleManager battle, Battery row, int wantedSeat)
        {
            var member = FindMember(row, out int seat, out bool occupied, wantedSeat);
            // A disappearing gunner must never turn a turret click into a
            // different takeover or a new replacement request.
            if (wantedSeat >= 0 && !member) return;
            if (member) { Join(row, member, seat); return; }
            if (occupied || row.ReplacementPending || Now < row.Ready ||
                !row.Gun.IsEmpty() || !Intact(row.Gun) || row.Template == null) return;
            // Re-crew this exact vehicle using the mission's own unit definitions.
            // Use the game's AI spawn routine, then the same takeover as for a live crew.
            // Never ask a VehicleSpawner to produce another vehicle.
            int token = session, choice = selection;
            busyUntil = Now + 20;
            row.Ready = busyUntil;
            // The menu can time out or close before the game's coroutine
            // finishes. Never start another crew for an outstanding request.
            row.ReplacementPending = true;
            int request = ++row.Request;
            Plugin.Info($"Replacing crew at {row.Label} #{row.Id} with {row.Template.Count} members ({row.Faction})");
            Action<Squad> ready = squad =>
            {
                try
                {
                    if (request != row.Request) return;
                    ++row.Request;
                    row.ReplacementPending = false;
                    if (token != session || !Plugin.InBattle) return;
                    scanAt = 0;
                    row.Ready = 0;
                    if (squad != null)
                    {
                        row.Crew = squad;
                        LogKits(row, squad, "Replacement");
                    }
                    // A later selection, a closed menu or a timeout invalidates
                    // this takeover. The spawned crew remains with its gun.
                    if (selection != choice || !DeploymentOpen() || Now >= busyUntil) return;
                    if (squad == null || !Intact(row.Gun) || row.Gun.IsLocked())
                    { busyUntil = 0; Plugin.Notify("Gun or replacement crew unavailable"); return; }
                    joining = row;
                    busyUntil = Now + 6;
                }
                catch (Exception e) { Plugin.Report("Crew callback", e); }
            };
            try
            {
                var spawn = SpawnManager.SpawnAISquadGlobal(row.Faction, row.Source ? row.Source.script_file : "",
                    row.Template.Create(), row.Gun.transform.position, 2f, row.Gun, ready, -1);
                battle.StartCoroutine(spawn);
            }
            catch { row.ReplacementPending = false; row.Ready = busyUntil = 0; throw; }
        }

        private void ClearRedeploy()
        {
            redeployQueued = false;
            redeploySource = null;
            redeployPlayer = null;
            if (redeployButton && redeployClick != null)
                redeployButton.onClick.RemoveListener(redeployClick);
            redeployClick = null;
            redeployButton = null;
            if (redeployCopy)
            {
                redeployCopy.SetActive(false);
                Object.Destroy(redeployCopy);
            }
            redeployCopy = null;
        }

        private bool UpdateRedeploy()
        {
            var pause = Plugin.Paused ? Pause.instance : null;
            var source = pause ? pause.respawnButton : null;
            var player = pause ? Soldier.CurrentControlledSoldierOrNull() : null;
            // An active native button (e.g. a pilot's) owns its own action.
            if (!source || source.activeSelf || !pause.pauseMenu ||
                !pause.pauseMenu.activeInHierarchy || !Living(player) || !source.transform.parent)
            {
                if (redeployCopy is not null) ClearRedeploy();
                return false;
            }
            if (!redeployCopy || redeploySource != source || redeployPlayer != player ||
                redeployCopy.transform.parent != source.transform.parent)
            {
                ClearRedeploy();
                if (!source.GetComponentInChildren<Button>(true)) return false;
                MakeRedeploy(source, player);
            }
            if (!redeployQueued) return false;
            redeployQueued = false;
            if (!redeployCopy.activeInHierarchy) return false;
            Plugin.Camera.Reset();
            redeployUntil = Now + 15;
            Plugin.Info("Redeploy requested through the pause menu.");
            pause.Surrender();
            return true;
        }

        private void MakeRedeploy(GameObject source, Soldier player)
        {
            // Use the pilot control's canvas, layout, localized caption, font
            // and button transitions. Replace the serialized click event on
            // the inactive copy before it can receive any player input.
            redeploySource = source;
            redeployPlayer = player;
            var copy = redeployCopy = Object.Instantiate(source, source.transform.parent, false);
            try
            {
                copy.name = "Artillery Redeploy";
                copy.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
                var button = redeployButton = copy.GetComponentInChildren<Button>(true);
                if (!button) throw new InvalidOperationException("Pause respawn control has no Button.");
                var text = copy.GetComponentInChildren<Text>(true);
                if (text && string.IsNullOrWhiteSpace(text.text)) text.text = "Redeploy";
                button.onClick = new Button.ButtonClickedEvent();
                Action press = () =>
                {
                    if (!Plugin.InBattle || !Plugin.Paused || !copy || copy != redeployCopy ||
                        !copy.activeInHierarchy || !button || !button.interactable ||
                        !source || source.activeSelf || !Living(player) ||
                        player != Soldier.CurrentControlledSoldierOrNull()) return;
                    button.interactable = false;
                    redeployQueued = true;
                };
                redeployClick = press;
                button.onClick.AddListener(redeployClick);
                button.enabled = true;
                button.interactable = true;
                copy.SetActive(true);
            }
            catch { ClearRedeploy(); throw; }
        }
    }
}
