using UnityEngine;

public partial class PigMultiplayerController
{
    public int InventoryMatchSeed => lastLaunchedMatchSeed;

    private void RegisterInventoryRpcs()
    {
        RegisterRpc("PR_InventoryRequest", OnInventoryRequest);
        RegisterRpc("PR_InventoryReply", OnInventoryReply);
        RegisterRpc("PR_InventoryWorld", OnInventoryWorld);
        RegisterRpc("PR_InventoryAck", OnInventoryAck);
        RegisterRpc("PR_InventoryShield", OnInventoryShield);
    }

    public void SendInventoryMessage(string rpc, ushort receiver, PigInventoryWorld.Message message)
    {
        if (!isInMatch || !InRoom) return;
        ProcedureParameters parameters = new ProcedureParameters();
        // 'data' is already included by ExtractFieldsFromParameters for every transport.
        parameters.Set("data", JsonUtility.ToJson(message));
        InvokeRpc(rpc, receiver, parameters);
    }

    private PigInventoryWorld.Message ReadInventoryMessage(ProcedureParameters parameters)
    {
        if (!isInMatch || PigGame.Instance == null || PigGame.Instance.matchEnded ||
            !parameters.Get("data", out string json) || string.IsNullOrEmpty(json)) return null;
        PigInventoryWorld.Message message = JsonUtility.FromJson<PigInventoryWorld.Message>(json);
        return message != null && message.seed == InventoryMatchSeed ? message : null;
    }

    private void OnInventoryRequest(ushort sender, ProcedureParameters parameters, uint callID, ITransportStreamReader reader)
    {
        PigInventoryWorld.Message message = ReadInventoryMessage(parameters);
        if (IsHost && message != null) PigInventoryWorld.Ensure().ReceiveRequest(sender, message);
    }
    private void OnInventoryReply(ushort sender, ProcedureParameters parameters, uint callID, ITransportStreamReader reader)
    {
        PigInventoryWorld.Message message = ReadInventoryMessage(parameters);
        if (sender == 0 && message != null) PigInventoryWorld.Ensure().ReceiveReply(message);
    }
    private void OnInventoryWorld(ushort sender, ProcedureParameters parameters, uint callID, ITransportStreamReader reader)
    {
        PigInventoryWorld.Message message = ReadInventoryMessage(parameters);
        if (sender == 0 && message != null) PigInventoryWorld.Ensure().ReceiveWorld(message);
    }
    private void OnInventoryAck(ushort sender, ProcedureParameters parameters, uint callID, ITransportStreamReader reader)
    {
        PigInventoryWorld.Message message = ReadInventoryMessage(parameters);
        if (IsHost && message != null) PigInventoryWorld.Ensure().ReceiveAck(sender, message);
    }

    public void SendInventoryShield(PigFighter fighter, int sequence)
    {
        SendInventoryMessage("PR_InventoryShield", (ushort)UserId.All, new PigInventoryWorld.Message
        {
            seed = InventoryMatchSeed, user = fighter.networkUserIndex, seq = sequence,
            points = fighter.shieldPoints, bubble = fighter.ItemBubbleRemaining
        });
    }
    private void OnInventoryShield(ushort sender, ProcedureParameters parameters, uint callID, ITransportStreamReader reader)
    {
        PigInventoryWorld.Message message = ReadInventoryMessage(parameters);
        if (message == null) return;
        PigFighter fighter = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)message.user);
        // Humans report only themselves; only the host may report its bots.
        if (fighter == null || (fighter.isAI ? sender != 0 : sender != message.user)) return;
        fighter.ApplyInventoryShield(message.seq, message.points, message.bubble);
    }
}
