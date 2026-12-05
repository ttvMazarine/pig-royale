using UnityEngine;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// ======================== BLOCK / PARRY NETWORKING (stage 4) ========================
// The defender decides. A hit on a pig that another machine owns (remote player, or the host's bot on a client) is
// sent to that owner as PR_HitReq; the owner resolves normal / blocked / parried with its real input and broadcasts
// PR_TakeDamage (with a "blk" flag) or PR_Parry. Projectiles and tsunamis carry a network id (same on every copy);
// touching someone else's pig holds the projectile until that owner's verdict, and the host accepts the first
// verdict per id (PR_ProjVerdict), so a projectile can never both hit and reflect on different machines.

/// <summary>A projectile that can be parried and reflected over the network.</summary>
public interface IPigParryable
{
    int NetId { get; }
    int NetGen { get; }                 // +1 on every reflect: verdicts for an older flight are ignored
    PigFighter NetOwner { get; }
    PigNetHold Hold { get; }
    Rigidbody NetBody { get; }
    void NetReflect(PigFighter parrier, Vector3 pos, Vector3 dir);
    void NetHit(PigFighter victim, Vector3 pos);
}

/// <summary>Projectile frozen at contact while it waits for the victim owner's verdict.</summary>
public sealed class PigNetHold
{
    public bool active;
    public float timer;
    public PigFighter victim;
    public Vector3 savedVelocity;
}

public static class PigParryNet
{
    private const int VerdictHit = 1, VerdictReflect = 2, VerdictWave = 3;
    private const float ClientExtraWait = 0.25f;   // clients wait a bit longer than the host so the host's timeout verdict wins

    private static readonly Dictionary<int, IPigParryable> s_Live = new Dictionary<int, IPigParryable>(64);
    private static readonly Dictionary<int, TsunamiWave> s_Waves = new Dictionary<int, TsunamiWave>(8);
    private static readonly HashSet<long> s_Decided = new HashSet<long>();    // owner side: already decided here
    private static readonly HashSet<long> s_Resolved = new HashSet<long>();   // host: first verdict per key wins
    private static readonly StringBuilder s_Sb = new StringBuilder(96);
    private static readonly char[] s_Sep = { '|' };

    public static bool InNet => PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;
    private static bool IsHost => InNet && PigMultiplayerController.Instance.IsHost;

    /// <summary>Bots (index 1000+) belong to the host (user 0); players to themselves.</summary>
    public static ushort OwnerUserOf(PigFighter f) => f.networkUserIndex >= 1000 ? (ushort)0 : f.networkUserIndex;

    private static long Key(int id, int gen) => ((long)id << 21) | (long)(gen & 0xFFFFF);
    private static long WaveVictimKey(int id, ushort victim) => ((long)id << 21) | (1L << 20) | victim;

    private static PigFighter Fighter(int userIndex) =>
        PigGame.Instance != null ? PigGame.Instance.GetFighterByNetworkUserIndex((ushort)userIndex) : null;

    // ---------------- Registry ----------------

    public static int Register(IPigParryable p, PigFighter owner)
    {
        if (!InNet || owner == null) return 0;
        int id = owner.NextProjectileId();
        s_Live[id] = p;
        return id;
    }

    /// <summary>Replica: a projectile spawned from the owner's message with the owner's id.</summary>
    public static void RegisterWithId(IPigParryable p, int id)
    {
        if (id != 0) s_Live[id] = p;
    }

    public static void Unregister(int id)
    {
        if (id != 0) s_Live.Remove(id);
    }

    public static int RegisterWave(TsunamiWave w, PigFighter owner)
    {
        if (!InNet || owner == null) return 0;
        int id = owner.NextProjectileId();
        s_Waves[id] = w;
        return id;
    }

    public static void UnregisterWave(int id)
    {
        if (id != 0) s_Waves.Remove(id);
    }

    /// <summary>New match: forget old ids.</summary>
    public static void ResetMatch()
    {
        s_Live.Clear(); s_Waves.Clear(); s_Decided.Clear(); s_Resolved.Clear();
    }

    // ---------------- Projectile contact ----------------

    /// <summary>
    /// A projectile touched an enemy pig. True = handled (reflected, holding for a verdict, or the verdict already
    /// applied) and the caller must return. False = do the normal hit now (offline and not parried).
    /// </summary>
    public static bool Contact(IPigParryable p, PigFighter victim)
    {
        PigFighter shooter = p.NetOwner;
        if (!InNet || p.NetId == 0)
        {
            if (shooter == null || !victim.TryParryProjectileHit(shooter)) return false;
            PigParry.ComputeReflect(victim, shooter, p.NetBody != null ? p.NetBody.linearVelocity : Vector3.zero, out Vector3 rp, out Vector3 rd);
            p.NetReflect(victim, rp, rd);
            return true;
        }
        if (p.Hold.active) return true;

        StartHold(p, victim);
        if (!victim.isNetworkRemote)
        {
            // I own the victim: decide now (the host applies at once, clients wait for the host's answer)
            if (s_Decided.Add(Key(p.NetId, p.NetGen))) Decide(p.NetId, p.NetGen, victim, shooter, p.Hold.savedVelocity, false);
        }
        else if (shooter != null && !shooter.isNetworkRemote)
        {
            // My shot reached someone else's pig: ask its owner (their copy of the shot may have flown differently)
            SendClaim(p.NetId, p.NetGen, victim);
        }
        return true;
    }

    private static void StartHold(IPigParryable p, PigFighter victim)
    {
        PigNetHold h = p.Hold;
        h.active = true;
        h.timer = PigBlockSettings.NetVerdictTimeout + (IsHost ? 0f : ClientExtraWait);
        h.victim = victim;
        Rigidbody b = p.NetBody;
        h.savedVelocity = b != null ? b.linearVelocity : Vector3.zero;
        if (b != null) b.linearVelocity = Vector3.zero;
    }

    /// <summary>Call first thing in the projectile's Update. True = holding (skip the rest of Update).</summary>
    public static bool TickHold(IPigParryable p, float dt)
    {
        PigNetHold h = p.Hold;
        if (!h.active) return false;
        if (p.NetBody != null) p.NetBody.linearVelocity = Vector3.zero;   // stays put even with gravity
        h.timer -= dt;
        if (h.timer > 0f) return true;

        // No verdict in time (lost / very late packet): it hits. The host settles it for everyone.
        h.active = false;
        PigFighter victim = h.victim;
        Vector3 pos = victim != null ? victim.transform.position + Vector3.up * 0.7f : Vector3.zero;
        if (IsHost) Arbitrate(p.NetId, p.NetGen, VerdictHit, victim, pos, Vector3.zero);
        else p.NetHit(victim, pos);
        return true;
    }

    private static void Decide(int id, int gen, PigFighter victim, PigFighter shooter, Vector3 incomingVel, bool allowGrace)
    {
        if (shooter != null && victim.TryParryProjectileHit(shooter, allowGrace))
        {
            PigParry.ComputeReflect(victim, shooter, incomingVel, out Vector3 pos, out Vector3 dir);
            Submit(id, gen, VerdictReflect, victim, pos, dir);
        }
        else
        {
            Submit(id, gen, VerdictHit, victim, victim.transform.position + Vector3.up * 0.7f, Vector3.zero);
        }
    }

    // ---------------- Tsunami ----------------

    /// <summary>Owner side, from the wave's own sweep: my pig parried the wave. True = submitted (the host flips it).</summary>
    public static bool WaveContact(int waveId, PigFighter victim, PigFighter waveOwner)
    {
        if (waveId == 0 || s_Decided.Contains(Key(waveId, 0))) return false;
        if (!victim.TryParryProjectileHit(waveOwner)) return false;
        s_Decided.Add(Key(waveId, 0));
        s_Decided.Add(WaveVictimKey(waveId, victim.networkUserIndex));
        Submit(waveId, 0, VerdictWave, victim, victim.transform.position, Vector3.zero);
        return true;
    }

    // ---------------- Verdicts (host arbitrated) ----------------

    private static void Submit(int id, int gen, int type, PigFighter who, Vector3 pos, Vector3 dir)
    {
        if (IsHost) { Arbitrate(id, gen, type, who, pos, dir); return; }
        SendVerdict(0, id, gen, type, who, pos, dir);
    }

    private static void Arbitrate(int id, int gen, int type, PigFighter who, Vector3 pos, Vector3 dir)
    {
        if (!s_Resolved.Add(Key(id, gen))) return;   // someone else's verdict got here first
        if (s_Resolved.Count > 8192) s_Resolved.Clear();
        SendVerdict((ushort)UserId.All, id, gen, type, who, pos, dir);
        ApplyVerdict(id, gen, type, who, pos, dir);
    }

    private static void ApplyVerdict(int id, int gen, int type, PigFighter who, Vector3 pos, Vector3 dir)
    {
        if (type == VerdictWave)
        {
            if (s_Waves.TryGetValue(id, out TsunamiWave w) && w != null && who != null)
            {
                if (who.isNetworkRemote) PigFighter.SpawnParryBurst(pos + Vector3.up * 0.9f);
                w.ApplyNetReflect(who, pos);
            }
            return;
        }
        if (!s_Live.TryGetValue(id, out IPigParryable p) || !(p is MonoBehaviour mb) || mb == null || p.NetGen != gen) return;
        p.Hold.active = false;
        if (type == VerdictReflect && who != null)
        {
            if (who.isNetworkRemote) PigFighter.SpawnParryBurst(pos - dir * 0.85f);
            p.NetReflect(who, pos, dir);
        }
        else
        {
            p.NetHit(who, pos);
        }
    }

    // ---------------- Messages ----------------

    private static string F(float v) => v.ToString("F3", CultureInfo.InvariantCulture);

    private static void Send(string rpc, ushort target)
    {
        var mp = PigMultiplayerController.Instance;
        if (mp == null || !mp.InRoom) { s_Sb.Length = 0; return; }
        ProcedureParameters p = new ProcedureParameters();
        p.Set("data", s_Sb.ToString());   // 'data' is serialized on every transport
        s_Sb.Length = 0;
        mp.InvokeRpc(rpc, target, p);
    }

    private static void SendVerdict(ushort target, int id, int gen, int type, PigFighter who, Vector3 pos, Vector3 dir)
    {
        s_Sb.Length = 0;
        s_Sb.Append(id).Append('|').Append(gen).Append('|').Append(type).Append('|').Append(who != null ? who.networkUserIndex : -1)
            .Append('|').Append(F(pos.x)).Append('|').Append(F(pos.y)).Append('|').Append(F(pos.z))
            .Append('|').Append(F(dir.x)).Append('|').Append(F(dir.y)).Append('|').Append(F(dir.z));
        Send("PR_ProjVerdict", target);
    }

    private static void SendClaim(int id, int gen, PigFighter victim)
    {
        s_Sb.Length = 0;
        s_Sb.Append(id).Append('|').Append(gen).Append('|').Append(victim.networkUserIndex);
        Send("PR_ProjClaim", OwnerUserOf(victim));
    }

    public static void SendHitRequest(PigFighter victim, PigFighter attacker, float amount, Vector3 knock, float force,
        PigKillCause cause, PigHitKind kind, int srcId)
    {
        s_Sb.Length = 0;
        s_Sb.Append(victim.networkUserIndex).Append('|').Append(attacker.networkUserIndex).Append('|').Append(F(amount))
            .Append('|').Append(F(knock.x)).Append('|').Append(F(knock.y)).Append('|').Append(F(knock.z))
            .Append('|').Append(F(force)).Append('|').Append((int)cause).Append('|').Append((int)kind).Append('|').Append(srcId);
        Send("PR_HitReq", OwnerUserOf(victim));
    }

    public static void BroadcastParry(PigFighter victim, PigFighter attacker, PigHitKind kind)
    {
        if (!InNet || attacker == null) return;
        Vector3 pos = victim.transform.position + Vector3.up * 0.8f;
        s_Sb.Length = 0;
        s_Sb.Append(victim.networkUserIndex).Append('|').Append(attacker.networkUserIndex).Append('|').Append((int)kind)
            .Append('|').Append(F(pos.x)).Append('|').Append(F(pos.y)).Append('|').Append(F(pos.z));
        Send("PR_Parry", (ushort)UserId.All);
    }

    private static string[] Fields(ProcedureParameters p, int min)
    {
        if (!InNet || PigGame.Instance == null || !p.Get("data", out string data) || string.IsNullOrEmpty(data)) return null;
        string[] f = data.Split(s_Sep);
        return f.Length >= min ? f : null;
    }

    private static int I(string s) { int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v); return v; }
    private static float Fl(string s) { float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v); return v; }

    /// <summary>PR_HitReq: I own the victim. Decide block / parry with my real state, then broadcast the result.</summary>
    public static void OnHitRequest(ushort fromUser, ProcedureParameters p)
    {
        string[] f = Fields(p, 10);
        if (f == null) return;
        PigFighter victim = Fighter(I(f[0]));
        PigFighter attacker = Fighter(I(f[1]));
        if (victim == null || victim.isNetworkRemote || attacker == null) return;
        float amount = Fl(f[2]);
        Vector3 knock = new Vector3(Fl(f[3]), Fl(f[4]), Fl(f[5]));
        float force = Fl(f[6]);
        PigKillCause cause = (PigKillCause)I(f[7]);
        PigHitKind kind = (PigHitKind)I(f[8]);
        int src = I(f[9]);

        if (kind == PigHitKind.Projectile && src != 0)
        {
            // Tsunami: already parried this wave myself, or parry it now -> the host flips it; no damage either way
            if (s_Decided.Contains(WaveVictimKey(src, victim.networkUserIndex))) return;
            if (!s_Decided.Contains(Key(src, 0)) && victim.TryParryProjectileHit(attacker, true))
            {
                s_Decided.Add(Key(src, 0));
                s_Decided.Add(WaveVictimKey(src, victim.networkUserIndex));
                Submit(src, 0, VerdictWave, victim, victim.transform.position, Vector3.zero);
                return;
            }
            kind = PigHitKind.Normal;
        }
        victim.TakeDamage(amount, knock, force, attacker, fromNetwork: true, cause: cause, hitKind: kind, resolveRequest: true);
    }

    /// <summary>PR_Parry from the victim's owner: show it, and stop / stun a parried melee attacker.</summary>
    public static void OnParry(ushort fromUser, ProcedureParameters p)
    {
        string[] f = Fields(p, 6);
        if (f == null) return;
        PigFighter victim = Fighter(I(f[0]));
        PigFighter attacker = Fighter(I(f[1]));
        if (victim == null || fromUser != OwnerUserOf(victim)) return;
        PigFighter.SpawnParryBurst(new Vector3(Fl(f[3]), Fl(f[4]), Fl(f[5])));
        if ((PigHitKind)I(f[2]) == PigHitKind.Melee && attacker != null) attacker.OnMeleeParried(victim);
    }

    /// <summary>PR_ProjClaim: the shooter says its shot reached my pig. Decide (once) even if my copy missed.</summary>
    public static void OnClaim(ushort fromUser, ProcedureParameters p)
    {
        string[] f = Fields(p, 3);
        if (f == null) return;
        int id = I(f[0]), gen = I(f[1]);
        PigFighter victim = Fighter(I(f[2]));
        if (victim == null || victim.isNetworkRemote || victim.isEliminated) return;
        if (!s_Decided.Add(Key(id, gen))) return;
        PigFighter shooter = Fighter(id >> 16);
        Vector3 vel = Vector3.zero;
        if (s_Live.TryGetValue(id, out IPigParryable proj) && proj is MonoBehaviour mb && mb != null)
        {
            vel = proj.Hold.active ? proj.Hold.savedVelocity : (proj.NetBody != null ? proj.NetBody.linearVelocity : Vector3.zero);
            if (proj.NetOwner != null) shooter = proj.NetOwner;   // after a reflect the owner differs from the id's
        }
        if (vel.sqrMagnitude < 0.01f && shooter != null) vel = (victim.transform.position - shooter.transform.position).normalized * 30f;
        Decide(id, gen, victim, shooter, vel, true);
    }

    /// <summary>PR_ProjVerdict: clients send to the host (it arbitrates); the host broadcasts the accepted one.</summary>
    public static void OnVerdict(ushort fromUser, ProcedureParameters p)
    {
        string[] f = Fields(p, 10);
        if (f == null) return;
        int id = I(f[0]), gen = I(f[1]), type = I(f[2]);
        int whoIdx = I(f[3]);
        PigFighter who = whoIdx >= 0 ? Fighter(whoIdx) : null;
        Vector3 pos = new Vector3(Fl(f[4]), Fl(f[5]), Fl(f[6]));
        Vector3 dir = new Vector3(Fl(f[7]), Fl(f[8]), Fl(f[9]));
        if (IsHost)
        {
            // Only the victim's owner may claim a verdict for its pig
            if (who == null || fromUser != OwnerUserOf(who)) return;
            Arbitrate(id, gen, type, who, pos, dir);
        }
        else if (fromUser == 0)
        {
            ApplyVerdict(id, gen, type, who, pos, dir);
        }
    }
}

public partial class PigMultiplayerController
{
    private void RegisterBlockRpcs()
    {
        RegisterRpc("PR_HitReq", (u, p, c, r) => PigParryNet.OnHitRequest(u, p));
        RegisterRpc("PR_Parry", (u, p, c, r) => PigParryNet.OnParry(u, p));
        RegisterRpc("PR_ProjClaim", (u, p, c, r) => PigParryNet.OnClaim(u, p));
        RegisterRpc("PR_ProjVerdict", (u, p, c, r) => PigParryNet.OnVerdict(u, p));
    }
}
