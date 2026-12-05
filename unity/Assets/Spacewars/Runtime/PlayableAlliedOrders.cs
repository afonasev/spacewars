using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;

namespace Spacewars.Runtime
{
    internal sealed partial class PlayableDomain
    {
        internal const string AlliedOrderSource = "allied-player-order";
        private const int AlliedOrderMarker = 0x414C4F31;
        private const int ReinforcingAlliedOrderMarker = 0x414C4F32;
        private const long AlliedRecruitmentInterval = 30;
        private const long AttackQuietTicks = 30 * 30;

        private sealed class AlliedAssignment
        {
            internal long Id, Sequence;
            internal PlayableOwner Bot;
            internal TeamSignalKind Kind;
            internal AlliedOrderForces Forces;
            internal AlliedDefenseDuration Duration;
            internal NavPoint Point;
            internal int[] Members;
            internal bool Arrived, Reinforcing;
            internal long? Deadline;

            internal PlayableAlliedOrder View() =>
                new PlayableAlliedOrder(Id, Bot, Kind, Forces, Duration, Point, Arrived, Deadline);
        }

        internal readonly struct AlliedOrderLine
        {
            internal readonly string Author, Text, VoiceKey;
            internal readonly int Team;
            internal readonly long Tick, OrderId;

            internal AlliedOrderLine(string author, int team, long tick, string text, string voiceKey, long orderId)
            {
                Author = author;
                Team = team;
                Tick = tick;
                Text = text;
                VoiceKey = voiceKey;
                OrderId = orderId;
            }
        }
        private readonly List<AlliedAssignment> alliedAssignments = new List<AlliedAssignment>();
        private readonly List<AlliedOrderLine> alliedOrderLines = new List<AlliedOrderLine>();
        private readonly HashSet<int> alliedOrderMembers = new HashSet<int>();
        private long nextAlliedOrderId = 1;

        internal static bool IsAlliedOrderCommand(PlayableCommandKind kind) => kind is
            PlayableCommandKind.AlliedAttack or PlayableCommandKind.AlliedDefend or
            PlayableCommandKind.MoveAlliedOrder or PlayableCommandKind.CancelAlliedOrder;

        private bool IsAssignedToAlliedOrder(int id) => alliedOrderMembers.Contains(id);

        internal AlliedOrderLine[] DrainAlliedOrderLines()
        {
            if (alliedOrderLines.Count == 0) return Array.Empty<AlliedOrderLine>();
            var result = alliedOrderLines.ToArray();
            alliedOrderLines.Clear();
            return result;
        }

        private PlayableAlliedOrder[] ProjectAlliedOrders(PlayableOwner viewer) =>
            offline == null || eliminated.Contains(viewer) || offline.Roster[(int)viewer].Control != OfflineControl.Human
                ? Array.Empty<PlayableAlliedOrder>()
                : alliedAssignments.Where(a => !Hostile(viewer, a.Bot)).Select(a => a.View()).ToArray();

        private PlayableCommandStatus ApplyAlliedOrder(PlayableCommand command, PlayableOwner author, out string message)
        {
            message = null;
            if (offline == null || offline.Roster[(int)author].Control != OfflineControl.Human ||
                command.Origin == PlayableOrderOrigin.Ai || command.Mode != PlayableOrderMode.Replace ||
                command.EntityIds.Count != 0)
                return PlayableCommandStatus.InvalidOwner;

            if (command.Kind is PlayableCommandKind.MoveAlliedOrder or PlayableCommandKind.CancelAlliedOrder)
            {
                var old = alliedAssignments.Find(a => a.Id == command.ProductionOrderId && !Hostile(author, a.Bot));
                if (old == null) return PlayableCommandStatus.InvalidTarget;
                if (command.Kind == PlayableCommandKind.MoveAlliedOrder)
                {
                    if (command.Target.Equals(old.Point)) return PlayableCommandStatus.InvalidTarget;
                    return old.Reinforcing ? IssueReinforcingAlliedOrder(old.Bot, old.Kind, command.Target, out message) :
                        IssueAlliedOrder(old.Bot, old.Kind, old.Forces, old.Duration, command.Target, old, out message);
                }

                if (!TryStopAlliedMembers(old, Array.Empty<int>())) return PlayableCommandStatus.Rejected;
                alliedAssignments.Remove(old);
                RefreshAlliedOrderMembers();
                AlliedOrderMessage(old.Bot, "Приказ отменён.");
                return PlayableCommandStatus.Applied;
            }

            var forces = (AlliedOrderForces)command.SiteId;
            var duration = (AlliedDefenseDuration)command.Pad;
            if (!Enum.IsDefined(typeof(AlliedOrderForces), forces) ||
                !Enum.IsDefined(typeof(AlliedDefenseDuration), duration) ||
                command.TargetId < 0 || command.TargetId > offline.Roster.Count ||
                !ValidAlliedPoint(command.Target))
                return PlayableCommandStatus.InvalidTarget;

            var kind = command.Kind == PlayableCommandKind.AlliedAttack ? TeamSignalKind.Attack : TeamSignalKind.Defend;
            bool reinforcing = command.SlotId == PlayableAlliedOrder.ReinforcingOrder;
            if (reinforcing ? forces != AlliedOrderForces.MainArmy || duration != AlliedDefenseDuration.FiveMinutes :
                command.SlotId != 0 || kind == TeamSignalKind.Attack && duration != AlliedDefenseDuration.Permanent)
                return PlayableCommandStatus.InvalidTarget;

            var bots = Owners.Where(bot => bot != author && !Hostile(author, bot) && !eliminated.Contains(bot) &&
                offline.Roster[(int)bot].Control == OfflineControl.Ai &&
                (command.TargetId == 0 || command.TargetId == (int)bot + 1));
            if (forces == AlliedOrderForces.FreeGroup && command.TargetId == 0)
            {
                bots = bots.Select(bot => (Bot: bot, Eta: AlliedApproachTime(bot,
                        SelectAlliedMembers(bot, forces, command.Target, null), command.Target)))
                    .Where(candidate => !double.IsPositiveInfinity(candidate.Eta))
                    .OrderBy(candidate => candidate.Eta).ThenBy(candidate => candidate.Bot).Select(candidate => candidate.Bot)
                    .ToArray();
            }

            bool accepted = false;
            foreach (var bot in bots)
            {
                if (reinforcing)
                {
                    accepted |= IssueReinforcingAlliedOrder(bot, kind, command.Target, out message) == PlayableCommandStatus.Applied;
                    continue;
                }
                var previous = forces == AlliedOrderForces.FreeGroup ? null :
                    alliedAssignments.Find(a => a.Bot == bot && a.Forces != AlliedOrderForces.FreeGroup);
                var result = IssueAlliedOrder(bot, kind, forces, duration, command.Target, previous, out message);
                if (result != PlayableCommandStatus.Applied) continue;
                accepted = true;
                if (forces == AlliedOrderForces.FreeGroup) break;
            }
            return accepted ? PlayableCommandStatus.Applied : PlayableCommandStatus.Rejected;
        }

        private bool ValidAlliedPoint(NavPoint point) =>
            !double.IsNaN(point.X) && !double.IsNaN(point.Z) &&
            Math.Abs(point.X) <= profile.ArenaHalfExtent && Math.Abs(point.Z) <= profile.ArenaHalfExtent;

        private PlayableCommandStatus IssueReinforcingAlliedOrder(PlayableOwner bot, TeamSignalKind kind,
            NavPoint point, out string message)
        {
            message = null;
            if (!ValidAlliedPoint(point) || eliminated.Contains(bot)) return PlayableCommandStatus.InvalidTarget;

            var previous = alliedAssignments.Where(order => order.Bot == bot).ToArray();
            var assignment = new AlliedAssignment
            {
                Id = nextAlliedOrderId,
                Bot = bot,
                Kind = kind,
                Forces = AlliedOrderForces.MainArmy,
                Duration = AlliedDefenseDuration.FiveMinutes,
                Point = point,
                Reinforcing = true,
                Deadline = Tick + PlayableAlliedOrder.Seconds(AlliedDefenseDuration.FiveMinutes) * 30L,
                Members = Array.Empty<int>()
            };
            var outcome = RecruitAlliedMembers(assignment, out message);
            if (outcome != PlayableCommandStatus.Applied) return outcome;

            nextAlliedOrderId++;
            foreach (var old in previous)
            {
                TryStopAlliedMembers(old, assignment.Members);
                alliedAssignments.Remove(old);
            }
            alliedAssignments.Add(assignment);
            RefreshAlliedOrderMembers();
            if (assignment.Members.Length == 0)
                AlliedOrderMessage(bot, "Приказ принят. Жду свободные войска.", orderId: assignment.Id);
            else
                AlliedOrderMessage(bot, "Выдвигаюсь · " + assignment.Members.Length + " ед.", "ally-advance", assignment.Id);
            return PlayableCommandStatus.Applied;
        }

        private PlayableCommandStatus RecruitAlliedMembers(AlliedAssignment assignment, out string message)
        {
            message = null;
            var loop = combatExecutionOwners?.Invoke().FirstOrDefault(owner => owner.OwnerId == OwnerName(assignment.Bot));
            var armies = loop?.ArmyState.Armies ?? Array.Empty<AiArmyState>();
            var guard = new HashSet<int>(armies.Where(army => army.Role == AiArmyRole.MobileDefense &&
                army.Phase != AiArmyPhase.Disbanded).SelectMany(army => army.Members));
            var independent = new HashSet<int>(armies.Where(army => army.Phase != AiArmyPhase.Disbanded &&
                army.Role is AiArmyRole.Raid or AiArmyRole.Scout or AiArmyRole.Transport or AiArmyRole.Escort)
                .SelectMany(army => army.Members));
            var present = new HashSet<int>(assignment.Members);
            var recruits = units.Values.Where(unit => unit.Owner == assignment.Bot && !present.Contains(unit.Id) &&
                !guard.Contains(unit.Id) && ReadyForAlliedOrder(unit, independent.Contains(unit.Id)))
                .Select(unit => unit.Id).OrderBy(id => id).ToArray();
            if (recruits.Length == 0) return PlayableCommandStatus.Applied;

            long sequence = AllocateAiSequence();
            var move = new PlayableCommand(navigation.Generation, sequence, OwnerName(assignment.Bot),
                PlayableCommandKind.AttackMove, recruits, assignment.Point, origin: PlayableOrderOrigin.Ai,
                source: AlliedOrderSource, jobId: assignment.Id, actionId: assignment.Id);
            var outcome = ApplyWithStatistics(move, out message, false);
            if (outcome == PlayableCommandStatus.Applied)
            {
                assignment.Sequence = sequence;
                assignment.Members = assignment.Members.Concat(recruits.Where(id =>
                    MatchesAlliedOrder(units[id], assignment))).OrderBy(id => id).ToArray();
                alliedOrderMembers.UnionWith(assignment.Members);
            }
            return outcome;
        }

        private bool ReadyForAlliedOrder(Unit unit, bool independent)
        {
            if (unit.Health <= 0 || unit.Kind == PlayableEntityKind.Skat || Materializing(unit) || Frozen(unit) ||
                nuclearEvacuations.ContainsKey(unit.Id) || !TryActor(unit.Id, out var actor) ||
                actor.Held && unit.LastOrder?.Origin != PlayableOrderOrigin.Ai)
                return false;

            bool independentTask = independent || unit.LastOrder?.Source is AiScoutPlanner.Policy or AiExplorerRaid.Policy;
            return !independentTask || (!actor.Moving && !navigation.IsPending(unit.Id) && unit.Target == 0);
        }

        private static bool MatchesAlliedOrder(Unit unit, AlliedAssignment assignment) =>
            unit.LastOrder is { Source: AlliedOrderSource } order && order.JobId == assignment.Id;

        private PlayableCommandStatus IssueAlliedOrder(PlayableOwner bot, TeamSignalKind kind, AlliedOrderForces forces,
            AlliedDefenseDuration duration, NavPoint point, AlliedAssignment previous, out string message)
        {
            message = null;
            if (!ValidAlliedPoint(point) || eliminated.Contains(bot)) return PlayableCommandStatus.InvalidTarget;
            var members = SelectAlliedMembers(bot, forces, point, previous);
            if (members.Length == 0) return PlayableCommandStatus.InvalidEntity;

            long id = nextAlliedOrderId;
            long sequence = AllocateAiSequence();
            var move = new PlayableCommand(navigation.Generation, sequence, OwnerName(bot), PlayableCommandKind.AttackMove,
                members, point, origin: PlayableOrderOrigin.Ai, source: AlliedOrderSource, jobId: id, actionId: id);
            var outcome = ApplyWithStatistics(move, out message, false);
            if (outcome != PlayableCommandStatus.Applied) return outcome;

            nextAlliedOrderId++;
            var replaced = alliedAssignments.Where(a => a == previous ||
                forces == AlliedOrderForces.All && a.Bot == bot).ToArray();
            foreach (var old in replaced)
            {
                TryStopAlliedMembers(old, members);
                alliedAssignments.Remove(old);
            }
            if (forces == AlliedOrderForces.MainArmy)
            {
                foreach (var active in alliedAssignments.Where(a => a.Bot == bot).ToArray())
                {
                    active.Members = active.Members.Except(members).ToArray();
                    if (active.Members.Length == 0) alliedAssignments.Remove(active);
                }
            }
            var assignment = new AlliedAssignment
            {
                Id = id, Sequence = sequence, Bot = bot, Kind = kind, Forces = forces,
                Duration = duration, Point = point, Members = members
            };
            alliedAssignments.Add(assignment);
            RefreshAlliedOrderMembers();
            string text = "Выдвигаюсь · " + members.Length + " ед.";
            AlliedOrderMessage(bot, text, "ally-advance", id);
            return PlayableCommandStatus.Applied;
        }

        private int[] SelectAlliedMembers(PlayableOwner bot, AlliedOrderForces forces, NavPoint point, AlliedAssignment released)
        {
            var available = units.Values.Where(u => u.Owner == bot && u.Health > 0 &&
                !Materializing(u) && TryActor(u.Id, out _)).OrderBy(u => u.Id).ToArray();
            if (forces == AlliedOrderForces.All) return available.Select(u => u.Id).ToArray();

            var registered = combatExecutionOwners?.Invoke().FirstOrDefault(loop => loop.OwnerId == OwnerName(bot));
            var armies = registered?.ArmyState.Armies.Where(a => a.Phase != AiArmyPhase.Disbanded).ToArray()
                ?? Array.Empty<AiArmyState>();
            var assignedElsewhere = new HashSet<int>(alliedAssignments.Where(a => a.Bot == bot && a != released)
                .SelectMany(a => a.Members));
            var guard = new HashSet<int>(armies.Where(a => a.Role == AiArmyRole.MobileDefense).SelectMany(a => a.Members));
            var combat = available.Where(u => u.Kind != PlayableEntityKind.Skat &&
                !assignedElsewhere.Contains(u.Id)).ToArray();

            if (forces == AlliedOrderForces.FreeGroup)
            {
                var releasedIds = new HashSet<int>(released?.Members ?? Array.Empty<int>());
                var activeArmy = new HashSet<int>(armies.Where(a => a.Phase is not (AiArmyPhase.Forming or AiArmyPhase.Staging))
                    .SelectMany(a => a.Members));
                var free = combat.Where(u => releasedIds.Contains(u.Id) ||
                    (!guard.Contains(u.Id) && !activeArmy.Contains(u.Id) && u.CurrentOrder == null && u.Target == 0))
                    .ToArray();
                return free.Select(u => new { Unit = u, Time = AlliedUnitApproach(u, point) })
                    .Where(x => !double.IsPositiveInfinity(x.Time))
                    .OrderBy(x => x.Time).ThenBy(x => x.Unit.Id)
                    .Take(Math.Max(1, (int)(registered?.TeamProfile.Value("armies.minimumUnits") ?? 1)))
                    .Select(x => x.Unit.Id).OrderBy(id => id).ToArray();
            }

            // A small bot can have all its fighters out as a free group.
            // A main-army order still has an army to call on in that case.
            if (combat.Length == 0)
                combat = available.Where(u => u.Kind != PlayableEntityKind.Skat).ToArray();
            if (combat.Length == 0) combat = available;
            var field = combat.Where(u => !guard.Contains(u.Id)).ToArray();
            if (field.Length == 0) field = combat.OrderByDescending(u => u.Health).Take(1).ToArray();
            if (field.Length == 0) return Array.Empty<int>();

            var fieldById = field.ToDictionary(u => u.Id);
            var main = armies.Where(a => a.Major && a.Role != AiArmyRole.MobileDefense)
                .Select(a => a.Members.Where(fieldById.ContainsKey).Select(id => fieldById[id]).ToArray())
                .Where(group => group.Length != 0)
                .OrderByDescending(group => group.Sum(u => PlayableUnitRules.Population(profile, u.Kind) * u.Health))
                .FirstOrDefault() ?? field;
            if (guard.Count == 0 && main.Length == combat.Length && main.Length > 1)
            {
                double share = registered?.TeamProfile.Value("team.minimumHomeReserveShare") ?? 0;
                int count = Math.Min(main.Length - 1, Math.Max(1, (int)Math.Ceiling(main.Length * share)));
                main = main.OrderByDescending(u => PlayableUnitRules.Population(profile, u.Kind) * u.Health)
                    .ThenBy(u => u.Id).Take(main.Length - count).ToArray();
            }
            return main.Select(u => u.Id).OrderBy(id => id).ToArray();
        }

        private double AlliedApproachTime(PlayableOwner bot, int[] members, NavPoint point) =>
            members.Where(id => units[id].Owner == bot).Select(id => AlliedUnitApproach(units[id], point))
                .DefaultIfEmpty(double.PositiveInfinity).Max();

        private double AlliedUnitApproach(Unit unit, NavPoint point)
        {
            if (!TryActor(unit.Id, out var actor)) return double.PositiveInfinity;
            if (unit.Air != null) return Distance(actor.Position, point) / actor.Speed;
            var geometry = ObservedGeometry(Vision(unit.Owner));
            var path = ObservedRouter(unit.Owner, geometry, profile.Navigation, actor.Radius, actor.Speed, actor.TurnSpeed)
                .FindPath(actor.Position, point);
            if (path == null || path.Length == 0) return double.PositiveInfinity;
            double distance = Distance(actor.Position, path[0]);
            for (int i = 1; i < path.Length; i++) distance += Distance(path[i - 1], path[i]);
            return distance / actor.Speed;
        }

        private bool TryStopAlliedMembers(AlliedAssignment assignment, int[] keep)
        {
            var members = assignment.Members.Where(id => !keep.Contains(id) &&
                units.TryGetValue(id, out var unit) && unit.Owner == assignment.Bot &&
                (assignment.Reinforcing ? MatchesAlliedOrder(unit, assignment) :
                    unit.LastOrder?.Sequence == assignment.Sequence)).ToArray();
            if (members.Length == 0) return true;
            var stop = new PlayableCommand(navigation.Generation, AllocateAiSequence(), OwnerName(assignment.Bot),
                PlayableCommandKind.Stop, members, origin: PlayableOrderOrigin.Ai,
                source: AlliedOrderSource, jobId: assignment.Id, actionId: assignment.Id);
            return ApplyWithStatistics(stop, out _, false) == PlayableCommandStatus.Applied;
        }

        private void RefreshAlliedOrderMembers()
        {
            alliedOrderMembers.Clear();
            foreach (var assignment in alliedAssignments)
                alliedOrderMembers.UnionWith(assignment.Members);
        }

        private void AdvanceAlliedOrders()
        {
            if (alliedAssignments.Count == 0) return;
            for (int index = alliedAssignments.Count - 1; index >= 0; index--)
            {
                var assignment = alliedAssignments[index];
                if (assignment.Reinforcing)
                {
                    AdvanceReinforcingAlliedOrder(assignment, index);
                    continue;
                }
                var remaining = assignment.Members.Where(id => units.TryGetValue(id, out var u) &&
                    u.Owner == assignment.Bot && u.Health > 0).ToArray();
                assignment.Members = remaining;
                if (eliminated.Contains(assignment.Bot) || remaining.Length == 0 || Outcome != PlayableMatchOutcome.Playing)
                {
                    alliedAssignments.RemoveAt(index);
                    continue;
                }

                bool fighting = remaining.Any(id => units[id].Target != 0 &&
                    Target(units[id].Target, out var position, out int health) && health > 0 &&
                    Distance(position, assignment.Point) <= profile.FollowDistance + profile.FollowArrivalTolerance +
                    PlayableUnitRules.Range(profile, units[id].Kind));
                if (!assignment.Arrived)
                {
                    var actors = remaining.Where(id => TryActor(id, out _)).ToArray();
                    if (actors.Length == 0 || actors.Any(id => navigation.IsPending(id) ||
                        !TryActor(id, out var n) || n.Moving || n.Outcome == NavigationOutcome.Waiting))
                        continue;
                    if (!actors.Any(id => TryActor(id, out var n) && n.Outcome == NavigationOutcome.Arrived))
                    {
                        alliedAssignments.RemoveAt(index);
                        AlliedOrderMessage(assignment.Bot, "Не могу добраться до точки.");
                        continue;
                    }
                    assignment.Arrived = true;
                    if (assignment.Kind == TeamSignalKind.Defend && assignment.Duration != AlliedDefenseDuration.Permanent)
                        assignment.Deadline = Tick + PlayableAlliedOrder.Seconds(assignment.Duration) * 30L;
                }

                if (assignment.Kind == TeamSignalKind.Attack)
                {
                    if (fighting) assignment.Deadline = null;
                    else assignment.Deadline ??= Tick + AttackQuietTicks;
                }
                if (!assignment.Deadline.HasValue || assignment.Deadline > Tick || fighting) continue;

                alliedAssignments.RemoveAt(index);
                AlliedOrderMessage(assignment.Bot, "Приказ выполнен.");
            }
            RefreshAlliedOrderMembers();
        }

        private void AdvanceReinforcingAlliedOrder(AlliedAssignment order, int index)
        {
            if (eliminated.Contains(order.Bot) || Outcome != PlayableMatchOutcome.Playing || order.Deadline <= Tick)
            {
                if (!eliminated.Contains(order.Bot) && Outcome == PlayableMatchOutcome.Playing)
                {
                    TryStopAlliedMembers(order, Array.Empty<int>());
                    AlliedOrderMessage(order.Bot, "Приказ выполнен.");
                }
                alliedAssignments.RemoveAt(index);
                return;
            }

            order.Members = order.Members.Where(id => units.TryGetValue(id, out var unit) &&
                unit.Owner == order.Bot && unit.Health > 0 && MatchesAlliedOrder(unit, order)).ToArray();
            if (!order.Arrived)
                order.Arrived = order.Members.Any(id => !navigation.IsPending(id) &&
                    TryActor(id, out var actor) && actor.Outcome == NavigationOutcome.Arrived);
            if (Tick % AlliedRecruitmentInterval == 0)
                RecruitAlliedMembers(order, out _);
        }

        private void AlliedOrderMessage(PlayableOwner bot, string text, string voice = null, long orderId = 0) =>
            alliedOrderLines.Add(new AlliedOrderLine(OwnerName(bot), TeamOf(bot), Tick, text, voice, orderId));

        private void WriteAlliedOrders(BinaryWriter writer)
        {
            if (nextAlliedOrderId == 1) return;
            writer.Write(ReinforcingAlliedOrderMarker);
            writer.Write(nextAlliedOrderId);
            writer.Write(alliedAssignments.Count);
            foreach (var order in alliedAssignments)
            {
                writer.Write(order.Id);
                writer.Write(order.Sequence);
                writer.Write((int)order.Bot);
                writer.Write((byte)order.Kind);
                writer.Write((byte)order.Forces);
                writer.Write((byte)order.Duration);
                WorldWire.Write(writer, order.Point);
                writer.Write(order.Arrived);
                writer.Write(order.Reinforcing);
                writer.Write(order.Deadline ?? -1);
                writer.Write(order.Members.Length);
                foreach (int id in order.Members) writer.Write(id);
            }
        }

        private void ReadAlliedOrders(BinaryReader reader)
        {
            if (reader.BaseStream.Position == reader.BaseStream.Length) return;
            int marker = reader.ReadInt32();
            if (marker != AlliedOrderMarker && marker != ReinforcingAlliedOrderMarker)
                throw new ArgumentException("Allied order extension.");
            nextAlliedOrderId = reader.ReadInt64();
            int count = reader.ReadInt32();
            if (nextAlliedOrderId < 1 || count < 0 || count > units.Count + (offline?.Roster.Count ?? 0))
                throw new ArgumentException("Allied order count.");

            for (int index = 0; index < count; index++)
            {
                var order = new AlliedAssignment
                {
                    Id = reader.ReadInt64(), Sequence = reader.ReadInt64(), Bot = (PlayableOwner)reader.ReadInt32(),
                    Kind = (TeamSignalKind)reader.ReadByte(), Forces = (AlliedOrderForces)reader.ReadByte(),
                    Duration = (AlliedDefenseDuration)reader.ReadByte(), Point = WorldWire.ReadPoint(reader),
                    Arrived = WorldWire.Boolean(reader)
                };
                order.Reinforcing = marker == ReinforcingAlliedOrderMarker && WorldWire.Boolean(reader);
                long deadline = reader.ReadInt64();
                if (deadline >= 0) order.Deadline = deadline;
                int members = reader.ReadInt32();
                if (offline == null || !HasOwner(order.Bot) || eliminated.Contains(order.Bot) ||
                    offline.Roster[(int)order.Bot].Control != OfflineControl.Ai || order.Id < 1 ||
                    order.Id >= nextAlliedOrderId || alliedAssignments.Any(a => a.Id == order.Id) || order.Sequence < (order.Reinforcing ? 0 : 1) ||
                    order.Kind is not (TeamSignalKind.Attack or TeamSignalKind.Defend) ||
                    !Enum.IsDefined(typeof(AlliedOrderForces), order.Forces) ||
                    !Enum.IsDefined(typeof(AlliedDefenseDuration), order.Duration) ||
                    !ValidAlliedPoint(order.Point) || deadline < -1 ||
                    (order.Reinforcing
                        ? deadline <= Tick || order.Forces != AlliedOrderForces.MainArmy ||
                            order.Duration != AlliedDefenseDuration.FiveMinutes
                        : !order.Arrived && deadline >= 0) ||
                    members < (order.Reinforcing ? 0 : 1) || members > units.Count)
                    throw new ArgumentException("Invalid allied order.");

                order.Members = new int[members];
                for (int member = 0; member < members; member++)
                {
                    int id = reader.ReadInt32();
                    if (!units.TryGetValue(id, out var unit) || unit.Owner != order.Bot || !alliedOrderMembers.Add(id))
                        throw new ArgumentException("Invalid allied order member.");
                    order.Members[member] = id;
                }
                alliedAssignments.Add(order);
            }
        }
    }
}
