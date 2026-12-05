using System;
using System.Collections.Generic;
using UnityEngine;

// One instance on the match's PigGame. Host owns counts and every loot transaction.
// Owners receive counts in command replies. Requests retry with the SAME sequence;
// host caches the reply, so packet loss or duplicate requests cannot grant/consume twice.
public sealed class PigInventoryWorld : MonoBehaviour
{
    [Serializable] public class Message
    {
        public int seed, seq, user, command, id, apples, shields, kind;
        public int owner;   // ground items dropped by a player: their user index + 1 (0 = nobody)
        public int reason;  // OpenChest replies: why the host said no (ChestReject*)
        public bool accepted;
        public float x, y, z, points, bubble;
    }
    private sealed class Bag
    {
        public int apples, shields, sequence;
        public bool dropped;
        public Message reply;
    }
    private sealed class Pending
    {
        public Message message;
        public PigFighter fighter;
        public float retry;
        public float sentAt;
        public int sends;
    }
    private sealed class Drop
    {
        public PigInventoryItem kind;
        public int owner;
        public Vector3 position;
        public GameObject visual;
        public float created;
    }
    private readonly Dictionary<PigFighter, Bag> bags = new Dictionary<PigFighter, Bag>();
    private readonly Dictionary<int, Drop> drops = new Dictionary<int, Drop>();
    private readonly Dictionary<PigFighter, Pending> pending = new Dictionary<PigFighter, Pending>();
    private readonly Dictionary<PigFighter, int> sequences = new Dictionary<PigFighter, int>();
    private readonly List<Message> events = new List<Message>();
    private readonly Dictionary<ushort, int> acknowledged = new Dictionary<ushort, int>();
    private readonly HashSet<int> openedChests = new HashSet<int>();
    private readonly List<int> expired = new List<int>();
    private readonly List<Pending> retryBuffer = new List<Pending>();
    private int nextDropId, receivedEvent;
    private float nextWorldSend, nextPickupScan;
    private bool finished;
    public bool Networked => PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom && PigMultiplayerController.Instance.isInMatch;
    public bool Authority => !Networked || PigMultiplayerController.Instance.IsHost;
    private int Seed => Networked ? PigMultiplayerController.Instance.InventoryMatchSeed : 0;

    public static PigInventoryWorld Ensure()
    {
        if (PigGame.Instance == null) return null;
        PigInventoryWorld world = PigGame.Instance.GetComponent<PigInventoryWorld>();
        return world != null ? world : PigGame.Instance.gameObject.AddComponent<PigInventoryWorld>();
    }
    private Bag GetBag(PigFighter fighter)
    {
        if (!bags.TryGetValue(fighter, out Bag bag)) { bag = new Bag(); bags.Add(fighter, bag); }
        return bag;
    }
    // Temporary chest-open network logging ([ChestNet] lines in the Console / Player.log). Set false to silence.
    public static bool DebugChestNet = true;
    public const int ChestRejectNone = 0, ChestRejectAlreadyOpened = 1, ChestRejectTooFar = 2, ChestRejectNotAlive = 3, ChestRejectBlocked = 4;
    private static readonly string[] ChestRejectNames = { "none", "already-opened", "too-far", "not-alive", "blocked" };
    private int debugChestIndex = -1;
    private float debugChestRequestTime;

    public bool IsPending(PigFighter fighter) => pending.ContainsKey(fighter);
    public bool HasDrop(int id) => drops.ContainsKey(id);
    /// <summary>What a ground item is (used to name item pings).</summary>
    public bool TryGetDropKind(int id, out PigInventoryItem kind)
    {
        bool found = drops.TryGetValue(id, out Drop drop);
        kind = found ? drop.kind : default;
        return found;
    }
    /// <summary>Nearest ground item within radius of point (used by smart pings).</summary>
    public bool TryFindDropNear(Vector3 point, float radius, out int id, out Vector3 position)
    {
        id = -1;
        position = Vector3.zero;
        float best = radius * radius;
        foreach (KeyValuePair<int, Drop> kv in drops)
        {
            float d = (kv.Value.position - point).sqrMagnitude;
            if (d <= best) { best = d; id = kv.Key; position = kv.Value.position; }
        }
        return id >= 0;
    }
    public bool Request(PigFighter fighter, PigInventoryCommand command, int id, int kind = 0)
    {
        if (finished || fighter == null || fighter.isNetworkRemote || IsPending(fighter)) return false;
        sequences.TryGetValue(fighter, out int sequence);
        sequences[fighter] = ++sequence;
        Message message = new Message { seed = Seed, seq = sequence, user = fighter.networkUserIndex, command = (int)command, id = id, kind = kind };
        pending[fighter] = new Pending { message = message, fighter = fighter, retry = Time.time + PigInventorySettings.NetworkRetry, sentAt = Time.time, sends = 1 };
        if (DebugChestNet && command == PigInventoryCommand.OpenChest && !fighter.isAI)
        {
            debugChestIndex = id;
            debugChestRequestTime = Time.realtimeSinceStartup;
            Debug.Log($"[ChestNet] request chest={id} seq={sequence} host={Authority} t={Time.realtimeSinceStartup:F3}");
        }
        if (Authority) ProcessRequest(message, fighter);
        else PigMultiplayerController.Instance.SendInventoryMessage("PR_InventoryRequest", 0, message);
        return true;
    }
    public void ReceiveRequest(ushort sender, Message message)
    {
        if (!Authority || !Networked || message.seed != Seed || message.user != sender) return;
        PigFighter fighter = PigGame.Instance.GetFighterByNetworkUserIndex(sender);
        if (fighter == null || fighter.isAI) return;
        ProcessRequest(message, fighter);
    }
    private void ProcessRequest(Message message, PigFighter fighter)
    {
        Bag bag = GetBag(fighter);
        if (message.seq == bag.sequence && bag.reply != null)
        {
            if (DebugChestNet && message.command == (int)PigInventoryCommand.OpenChest)
                Debug.Log($"[ChestNet] host re-sent cached reply chest={message.id} seq={message.seq} user={message.user} (a reply was lost or slow)");
            Reply(fighter, bag.reply);
            return;
        }
        if (message.seq != bag.sequence + 1) return;
        bool alive = !fighter.isEliminated && !fighter.isDowned && !fighter.isSkydiving && !fighter.isBattleBusPassenger;
        bool accepted = false;
        int reason = ChestRejectNone;
        PigInventoryCommand command = (PigInventoryCommand)message.command;
        if (command == PigInventoryCommand.OpenChest && BlitzIslandGenerator.Instance != null)
        {
            PigLootChest chest = BlitzIslandGenerator.Instance.GetChestByIndex(message.id);
            // Same distance formula as the client's search, plus a margin for the host's slightly old copy of a client's pig
            float limit = PigLootChest.INTERACT_RANGE + PigLootChest.HOST_RANGE_MARGIN;
            float distSq = chest != null ? PigLootChest.InteractDistanceSq(fighter.transform.position, chest.transform.position) : float.MaxValue;
            if (!alive) reason = ChestRejectNotAlive;
            else if (chest == null || chest.isOpened || openedChests.Contains(message.id)) reason = ChestRejectAlreadyOpened;
            else if (distSq > limit * limit) reason = ChestRejectTooFar;
            else if (!PigLootChest.HasLineOfSight(fighter.transform.position, chest)) reason = ChestRejectBlocked;
            if (DebugChestNet && !fighter.isAI)
                Debug.Log($"[ChestNet] host {(reason == ChestRejectNone ? "ACCEPT" : "REJECT")} chest={message.id} seq={message.seq} user={message.user} " +
                    $"reason={ChestRejectNames[reason]} dist={Mathf.Sqrt(distSq):F2} limit={limit:F2}");
            if (reason == ChestRejectNone)
            {
                accepted = true;
                openedChests.Add(message.id);
                Emit(new Message { command = 2, id = message.id });
                // Host chooses ONCE and broadcasts the resulting drops/counts. Peers never reroll loot.
                // Training: the lesson chest always drops one apple and one shield on the ground (teaches pickups)
                if (PigTraining.Active != null && PigTraining.Active.IsLessonChest(chest))
                {
                    Spawn(PigInventoryItem.Apple, chest.transform.position, 0);
                    Spawn(PigInventoryItem.Shield, chest.transform.position, 1);
                }
                int count = PigTraining.Active != null && PigTraining.Active.IsLessonChest(chest) ? 0
                    : UnityEngine.Random.Range(PigInventorySettings.ChestMinItems, PigInventorySettings.ChestMaxItems + 1);
                for (int i = 0; i < count; i++)
                {
                    PigInventoryItem item = UnityEngine.Random.value < PigInventorySettings.ChestAppleChance ? PigInventoryItem.Apple : PigInventoryItem.Shield;
                    if (!Add(bag, item)) Spawn(item, chest.transform.position, i);
                }
            }
        }
        else if (alive && command == PigInventoryCommand.Pickup && drops.TryGetValue(message.id, out Drop drop) &&
            !IgnoresPickup(drop, fighter) &&
            Vector3.Distance(fighter.transform.position, drop.position) <= PigInventorySettings.PickupRange + 1f && Add(bag, drop.kind))
        {
            accepted = true;
            Emit(new Message { command = 1, id = message.id });
        }
        else if (alive && command == PigInventoryCommand.UseApple && bag.apples > 0 && fighter.currentHP < fighter.maxHP)
        { bag.apples--; accepted = true; }
        else if (alive && command == PigInventoryCommand.UseShield && bag.shields > 0 && fighter.shieldPoints < PigInventorySettings.MaxShield)
        { bag.shields--; accepted = true; }
        else if (alive && command == PigInventoryCommand.Drop)
        {
            // id = how many, kind = which item. Never more than the host's own count, so drops can't duplicate.
            bool apple = message.kind == (int)PigInventoryItem.Apple;
            int count = Mathf.Min(Mathf.Max(1, message.id), apple ? bag.apples : bag.shields);
            if (count > 0)
            {
                if (apple) bag.apples -= count; else bag.shields -= count;
                accepted = true;
                Vector3 origin = GetDropOrigin(fighter);
                int owner = fighter.isAI ? 0 : fighter.networkUserIndex + 1;
                for (int i = 0; i < count; i++)
                    Spawn(apple ? PigInventoryItem.Apple : PigInventoryItem.Shield, origin, i, owner, count > 1 ? PigInventorySettings.DropSpread : 0f);
            }
        }
        bag.sequence = message.seq;
        bag.reply = new Message { seed = Seed, user = message.user, seq = message.seq, command = message.command, id = message.id,
            accepted = accepted, apples = bag.apples, shields = bag.shields, reason = reason };
        Reply(fighter, bag.reply);
    }
    private bool Add(Bag bag, PigInventoryItem item)
    {
        if (item == PigInventoryItem.Apple) { if (bag.apples >= PigInventorySettings.AppleStack) return false; bag.apples++; }
        else { if (bag.shields >= PigInventorySettings.ShieldStack) return false; bag.shields++; }
        return true;
    }
    private void Reply(PigFighter fighter, Message reply)
    {
        if (!fighter.isNetworkRemote) ReceiveReply(reply, fighter);
        else PigMultiplayerController.Instance.SendInventoryMessage("PR_InventoryReply", fighter.networkUserIndex, reply);
    }
    public void ReceiveReply(Message message, PigFighter localFighter = null)
    {
        if (message.seed != Seed) return;
        PigFighter fighter = localFighter != null ? localFighter : PigGame.Instance.GetFighterByNetworkUserIndex((ushort)message.user);
        if (fighter == null || !pending.TryGetValue(fighter, out Pending transaction) || transaction.message.seq != message.seq) return;
        pending.Remove(fighter);
        fighter.SetInventory(fighter.isEliminated ? 0 : message.apples, fighter.isEliminated ? 0 : message.shields);
        PigInventoryCommand command = (PigInventoryCommand)message.command;
        if (command == PigInventoryCommand.UseApple || command == PigInventoryCommand.UseShield)
            fighter.CompleteInventoryUse(command, message.accepted);
        else if (command == PigInventoryCommand.Drop)
            fighter.CompleteInventoryDrop(message.accepted);
        else if (command == PigInventoryCommand.OpenChest && !fighter.isAI)
        {
            if (DebugChestNet)
                Debug.Log($"[ChestNet] reply chest={message.id} accepted={message.accepted} reason={ChestRejectNames[Mathf.Clamp(message.reason, 0, ChestRejectNames.Length - 1)]} " +
                    $"after {(Time.realtimeSinceStartup - debugChestRequestTime) * 1000f:F0} ms, sends={transaction.sends}");
            fighter.CompleteChestOpen(message.id, message.accepted, message.reason);
        }
    }
    /// <summary>A dropper's own items ignore them for DropSelfPickupDelay (so walking over doesn't grab them right back).</summary>
    /// <summary>Nearest ground item the fighter still has room for (bots walk to it when calm). Allocation-free.</summary>
    public bool TryFindNearestDrop(PigFighter fighter, float range, out Vector3 position)
    {
        position = Vector3.zero;
        float best = range * range;
        bool found = false;
        foreach (var pair in drops)
        {
            Drop d = pair.Value;
            if (d.kind == PigInventoryItem.Apple ? fighter.goldenApples >= PigInventorySettings.AppleStack : fighter.shieldItems >= PigInventorySettings.ShieldStack) continue;
            if (IgnoresPickup(d, fighter)) continue;
            float sq = (d.position - fighter.transform.position).sqrMagnitude;
            if (sq < best) { best = sq; position = d.position; found = true; }
        }
        return found;
    }

    private static bool IgnoresPickup(Drop drop, PigFighter fighter)
    {
        return drop.owner != 0 && !fighter.isAI && drop.owner == fighter.networkUserIndex + 1 &&
            Time.time - drop.created < PigInventorySettings.DropSelfPickupDelay;
    }
    /// <summary>A little in front of the pig, pulled back if a wall is in the way.</summary>
    private static Vector3 GetDropOrigin(PigFighter fighter)
    {
        Vector3 forward = fighter.transform.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
        Vector3 start = fighter.transform.position + Vector3.up * 0.6f;
        float distance = PigInventorySettings.DropForwardDistance;
        if (Physics.Raycast(start, forward, out RaycastHit hit, distance + 0.3f, ~(1 << 2), QueryTriggerInteraction.Ignore))
            distance = Mathf.Max(0f, hit.distance - 0.35f);
        return fighter.transform.position + forward * distance;
    }
    private void Spawn(PigInventoryItem kind, Vector3 origin, int offset) => Spawn(kind, origin, offset, 0, 1.25f);
    private void Spawn(PigInventoryItem kind, Vector3 origin, int offset, int owner, float radius)
    {
        float angle = offset * 2.4f;
        Vector3 position = origin + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
        float ground = PigFighter.GetGroundHeight(position, null, 1f);
        if (ground < -800f && BlitzIslandGenerator.Instance != null)
            ground = BlitzIslandGenerator.Instance.GetWorldHeight(position.x, position.z);
        position.y = (ground < -800f ? origin.y : ground) + 0.45f;
        Emit(new Message { command = 0, id = ++nextDropId, kind = (int)kind, x = position.x, y = position.y, z = position.z, owner = owner });
    }
    private void Emit(Message message)
    {
        message.seed = Seed;
        message.seq = events.Count + 1;
        events.Add(message);
        ApplyWorldEvent(message);
        // Push new events right away to clients that are caught up, instead of waiting for the next 0.3 s resend tick
        if (Authority && Networked)
        {
            foreach (var player in PigMultiplayerController.Instance.lobbyPlayers)
            {
                if (player == null || player.index == 0) continue;
                acknowledged.TryGetValue(player.index, out int cursor);
                if (cursor == message.seq - 1)
                    PigMultiplayerController.Instance.SendInventoryMessage("PR_InventoryWorld", player.index, message);
            }
        }
    }
    private void ApplyWorldEvent(Message message)
    {
        if (message.command == 2)
        {
            PigLootChest chest = BlitzIslandGenerator.Instance != null ? BlitzIslandGenerator.Instance.GetChestByIndex(message.id) : null;
            if (DebugChestNet && !Authority && message.id == debugChestIndex)
                Debug.Log($"[ChestNet] world event opened chest={message.id} {(Time.realtimeSinceStartup - debugChestRequestTime) * 1000f:F0} ms after request " +
                    $"(event seq={message.seq}; before this fix the chest only opened here)");
            if (chest != null) chest.MarkOpened();
        }
        else if (message.command == 1)
        {
            if (drops.TryGetValue(message.id, out Drop old)) { Destroy(old.visual); drops.Remove(message.id); }
        }
        else if (!drops.ContainsKey(message.id))
        {
            GameObject visual = new GameObject("GroundItem_" + message.id);
            visual.transform.SetParent(transform, false);
            Vector3 position = new Vector3(message.x, message.y, message.z);
            visual.transform.position = position;
            if (message.kind == (int)PigInventoryItem.Apple)
            { PigAbilityVisuals.BuildGoldenAppleModel(visual); visual.transform.localScale = Vector3.one * 0.55f; }
            else PigInventoryVisuals.CreateShield(visual.transform, 0.7f, 0f);
            foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            Light glow = visual.AddComponent<Light>();
            glow.color = message.kind == 0 ? new Color(1f, 0.75f, 0.1f) : new Color(0.15f, 0.6f, 1f);
            glow.range = 2f; glow.intensity = 0.65f; glow.shadows = LightShadows.None;
            drops[message.id] = new Drop { visual = visual, position = position, kind = (PigInventoryItem)message.kind, created = Time.time, owner = message.owner };
        }
    }
    public void ReceiveWorld(Message message)
    {
        if (Authority || message.seed != Seed) return;
        if (message.seq == receivedEvent + 1) { ApplyWorldEvent(message); receivedEvent++; }
        PigMultiplayerController.Instance.SendInventoryMessage("PR_InventoryAck", 0, new Message { seed = Seed, seq = receivedEvent });
    }
    public void ReceiveAck(ushort sender, Message message)
    {
        if (!Authority || message.seed != Seed || message.seq < 0 || message.seq > events.Count) return;
        acknowledged.TryGetValue(sender, out int previous);
        acknowledged[sender] = Mathf.Max(previous, message.seq);
    }
    private void Update()
    {
        if (finished || PigGame.Instance == null) return;
        if (PigGame.Instance.matchEnded)
        {
            foreach (Drop drop in drops.Values) if (drop.visual != null) Destroy(drop.visual);
            drops.Clear(); pending.Clear(); events.Clear(); finished = true; return;
        }
        if (PigGame.Instance.isPaused) return;
        foreach (var pair in drops)
        {
            Drop drop = pair.Value;
            drop.visual.transform.position = drop.position + Vector3.up * (Mathf.Sin(Time.time * 2.5f + pair.Key) * 0.12f);
            drop.visual.transform.Rotate(0f, 65f * Time.deltaTime, 0f);
        }
        if (Authority)
        {
            foreach (PigFighter fighter in PigGame.Instance.allFighters)
            {
                if (fighter == null || !fighter.isEliminated) continue;
                Bag bag = GetBag(fighter);
                if (bag.dropped) continue;
                bag.dropped = true;
                int offset = 0;
                for (int i = 0; i < bag.apples; i++) Spawn(PigInventoryItem.Apple, fighter.transform.position, offset++);
                for (int i = 0; i < bag.shields; i++) Spawn(PigInventoryItem.Shield, fighter.transform.position, offset++);
                bag.apples = bag.shields = 0;
                fighter.SetInventory(0, 0);
            }
            expired.Clear();
            foreach (var pair in drops) if (Time.time - pair.Value.created >= PigInventorySettings.DropLifetime) expired.Add(pair.Key);
            foreach (int id in expired) Emit(new Message { command = 1, id = id });
            if (Networked && Time.time >= nextWorldSend)
            {
                nextWorldSend = Time.time + PigInventorySettings.NetworkRetry;
                foreach (var player in PigMultiplayerController.Instance.lobbyPlayers)
                {
                    if (player == null || player.index == 0) continue;
                    acknowledged.TryGetValue(player.index, out int cursor);
                    for (int i = cursor; i < Mathf.Min(cursor + 8, events.Count); i++)
                        PigMultiplayerController.Instance.SendInventoryMessage("PR_InventoryWorld", player.index, events[i]);
                }
            }
        }
        retryBuffer.Clear();
        foreach (Pending transaction in pending.Values) if (Time.time >= transaction.retry) retryBuffer.Add(transaction);
        foreach (Pending transaction in retryBuffer)
        {
            transaction.retry = Time.time + PigInventorySettings.NetworkRetry;
            transaction.sends++;
            if (DebugChestNet && transaction.message.command == (int)PigInventoryCommand.OpenChest && !transaction.fighter.isAI)
                Debug.Log($"[ChestNet] retry #{transaction.sends - 1} chest={transaction.message.id} seq={transaction.message.seq} (no reply yet)");
            if (Authority) ProcessRequest(transaction.message, transaction.fighter);
            else PigMultiplayerController.Instance.SendInventoryMessage("PR_InventoryRequest", 0, transaction.message);
        }
        if (Time.time < nextPickupScan) return;
        nextPickupScan = Time.time + 0.2f;
        foreach (PigFighter fighter in PigGame.Instance.allFighters)
        {
            if (fighter == null || fighter.isNetworkRemote || fighter.isEliminated || fighter.isDowned || fighter.isSkydiving ||
                fighter.isBattleBusPassenger || fighter.IsUsingItem || IsPending(fighter)) continue;
            int candidate = -1;
            foreach (var pair in drops)
            {
                if ((pair.Value.kind == PigInventoryItem.Apple ? fighter.goldenApples >= PigInventorySettings.AppleStack : fighter.shieldItems >= PigInventorySettings.ShieldStack)) continue;
                if (IgnoresPickup(pair.Value, fighter)) continue;
                if (Vector3.Distance(fighter.transform.position, pair.Value.position) <= PigInventorySettings.PickupRange) { candidate = pair.Key; break; }
            }
            if (candidate >= 0) Request(fighter, PigInventoryCommand.Pickup, candidate);
            else if (fighter.isAI && BlitzIslandGenerator.Instance != null)
            {
                PigLootChest chest = BlitzIslandGenerator.Instance.FindNearestUnopenedChest(fighter.transform.position);
                if (chest != null) Request(fighter, PigInventoryCommand.OpenChest, chest.chestIndex);
            }
        }
    }
}
