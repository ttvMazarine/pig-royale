using UnityEngine;

// ======================== SHOT SYNC (exact projectile replay on every machine) ========================
// The owner of an aimed [Q] shot (player or host bot) captures origin, body yaw and the real aim point (crosshair ray +
// aim assist, or the bot's lead aim) and sends them in PR_Ability (px/py/pz, ry, kx/ky/kz). Replicas fire from exactly
// those values instead of guessing from their delayed copy of the shooter. Jack-o'-Barrage bombs go one by one in PR_Shot.
public partial class PigFighter
{
    private bool shotOverride;
    private Vector3 shotOrigin;
    private float shotYaw;
    private Vector3 shotAim;

    // Remote players: replicated crosshair look direction (deg; pitch + = up). NaN pitch = peer didn't send it.
    [System.NonSerialized] public float netAimPitch = float.NaN;
    [System.NonSerialized] public float netAimYaw;

    public void ApplyAimFromNetwork(float aimPitch, float aimYaw)
    {
        if (!isNetworkRemote) return;
        if (!float.IsNaN(aimPitch)) netAimPitch = aimPitch;
        netAimYaw = aimYaw;
    }

    /// <summary>Replica fallback aim (nothing replayed it exactly): the replicated crosshair direction from eye height.</summary>
    private Vector3 GetReplicatedAimPoint(float maxRange)
    {
        float pitch = float.IsNaN(netAimPitch) ? Mathf.Clamp(14f - lookPitch, -35f, 35f) : netAimPitch;
        Vector3 dir = Quaternion.Euler(-pitch, netAimYaw, 0f) * Vector3.forward;
        return transform.position + Vector3.up * 1.6f + dir * Mathf.Min(maxRange, 40f);
    }

    /// <summary>Replicas: turn the body to the shot's yaw at once so the projectile leaves from the pig's front.</summary>
    public void SnapFacingYaw(float yaw)
    {
        Quaternion r = Quaternion.Euler(0f, yaw, 0f);
        transform.rotation = r;
        netTargetRot = r;
    }

    public bool HasShotOverride => shotOverride;
    public Vector3 ShotOrigin => shotOrigin;
    public float ShotYaw => shotYaw;
    public Vector3 ShotAimPoint => shotAim;

    /// <summary>Where the current shot starts from: the captured origin while firing a synced shot, else the pig.</summary>
    private Vector3 ShotPos => shotOverride ? shotOrigin : transform.position;
    private Vector3 ShotFwd => shotOverride ? Quaternion.Euler(0f, shotYaw, 0f) * Vector3.forward : transform.forward;

    /// <summary>Aim range each projectile [Q] uses for its crosshair ray; 0 = not an aimed shot.</summary>
    private static float ShotAimRange(PigAbilityType t)
    {
        switch (t)
        {
            case PigAbilityType.PumpkinBomb:     return 60f;
            case PigAbilityType.AppleRocket:     return 75f;
            case PigAbilityType.WildWestLasso:   return 45f;
            case PigAbilityType.BlizzardSlam:    return 60f;   // Holiday Present
            case PigAbilityType.TidalBubble:     return 60f;
            case PigAbilityType.HostileTakeover: return 40f;   // money bags
            default: return 0f;
        }
    }

    /// <summary>Owner side, just before the [Q] fires and is replicated.</summary>
    private void CaptureShot()
    {
        shotOverride = false;
        float range = ShotAimRange(abilityType);
        if (range <= 0f) return;
        shotAim = GetAimTargetPoint(range);
        shotOrigin = transform.position;
        shotYaw = transform.eulerAngles.y;
        shotOverride = true;
    }

    /// <summary>Replica side: PR_Ability carried the owner's shot.</summary>
    public void SetShotOverride(Vector3 origin, float yaw, Vector3 aimPoint)
    {
        shotOrigin = origin;
        shotYaw = yaw;
        shotAim = aimPoint;
        shotOverride = true;
        if (isNetworkRemote) SnapFacingYaw(yaw);
    }
}

public partial class PigMultiplayerController
{
    public const int ShotBarrageBomb = 1;
    public const int ShotMinigunStop = 2;   // War Pig stream ended (cooldown starts)
    public const int ShotMinigunAim = 3;    // War Pig aim point while firing (~5 Hz); kx/ky/kz = aim point
    public const int ShotSwarmLaunch = 4;   // War Pig swarm rocket: px/py/pz spawn, kx/ky/kz velocity, idx network id
    public const int ShotSwarmAim = 5;      // War Pig swarm steering point (~12 Hz); kx/ky/kz = aim point
    public const int ShotSwarmSteerEnd = 6; // War Pig swarm steering ended (rockets fly straight)

    private void RegisterShotRpcs()
    {
        RegisterRpc("PR_Shot", OnRpcShot);
    }

    /// <summary>One projectile with its exact spawn and launch velocity (barrage bombs).</summary>
    public void SendShot(ushort userIndex, int shotType, Vector3 spawn, Vector3 velocity, int idx = 0)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)userIndex);
        p.Set("t", shotType);
        if (idx != 0) p.Set("idx", idx);   // swarm rocket network id
        p.Set("px", spawn.x); p.Set("py", spawn.y); p.Set("pz", spawn.z);
        p.Set("kx", velocity.x); p.Set("ky", velocity.y); p.Set("kz", velocity.z);
        InvokeRpc("PR_Shot", (ushort)UserId.All, p);
    }

    private void OnRpcShot(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (!isInMatch || PigGame.Instance == null) return;
        p.Get("user", out int user);
        p.Get("t", out int shotType);
        PigFighter f = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)user);
        if (f == null || !f.isNetworkRemote || f.isEliminated) return;
        p.Get("px", out float px); p.Get("py", out float py); p.Get("pz", out float pz);
        p.Get("kx", out float kx); p.Get("ky", out float ky); p.Get("kz", out float kz);
        if (shotType == ShotMinigunStop) { f.StopMinigun(false); return; }
        if (shotType == ShotSwarmLaunch)
        {
            p.Get("idx", out int rocketId);
            f.OnNetSwarmLaunch(new Vector3(px, py, pz), new Vector3(kx, ky, kz), rocketId);
            return;
        }
        if (shotType == ShotSwarmAim) { f.SetSwarmNetAim(new Vector3(kx, ky, kz)); return; }
        if (shotType == ShotSwarmSteerEnd) { f.EndSwarmSteeringFromNetwork(); return; }
        if (shotType == ShotMinigunAim)
        {
            if (!f.IsMinigunActive) f.StartMinigunFromNetwork();   // the start (PR_Ability) was lost or late
            f.SetMinigunNetAim(new Vector3(kx, ky, kz));
            return;
        }
        if (shotType == ShotBarrageBomb)
        {
            if (kx * kx + kz * kz > 0.01f) f.SnapFacingYaw(Mathf.Atan2(kx, kz) * Mathf.Rad2Deg);
            BarragePumpkinBomb.Launch(f, new Vector3(px, py, pz), new Vector3(kx, ky, kz));
            SoundManager.PlayMissileLaunch(f.transform.position, f);
        }
    }
}
