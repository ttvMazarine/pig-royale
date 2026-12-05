using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using Unity.Networking.Transport;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

// Lightweight native P2P RPC parameter & transport types (replacing removed Alteruna SDK)
public enum UserId : ushort
{
    All = 65535
}

public interface ITransportStreamReader { }

public class Room
{
    public string Name = "";
}

public class ProcedureParameters
{
    private readonly Dictionary<string, int> intValues = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, float> floatValues = new Dictionary<string, float>(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> boolValues = new Dictionary<string, bool>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> stringValues = new Dictionary<string, string>(StringComparer.Ordinal);

    public void Set(string name, int value) { if (name != null) intValues[name] = value; }
    public void Set(string name, float value) { if (name != null) floatValues[name] = value; }
    public void Set(string name, bool value) { if (name != null) boolValues[name] = value; }
    public void Set(string name, string value) { if (name != null) stringValues[name] = value ?? ""; }

    public bool Get(string name, out int value)
    {
        if (name != null && intValues.TryGetValue(name, out value)) return true;
        value = 0;
        return false;
    }

    public bool Get(string name, out float value)
    {
        if (name != null && floatValues.TryGetValue(name, out value)) return true;
        value = 0f;
        return false;
    }

    public bool Get(string name, out bool value)
    {
        if (name != null && boolValues.TryGetValue(name, out value)) return true;
        value = false;
        return false;
    }

    public bool Get(string name, out string value)
    {
        if (name != null && stringValues.TryGetValue(name, out value)) return true;
        value = null;
        return false;
    }
}

public delegate void RemoteProcedure(ushort fromUser, ProcedureParameters parameters, uint callId, ITransportStreamReader processor);

/// <summary>
/// Core Multiplayer Controller for Pig Royale.
/// Supports true P2P hosting and joining over any player's Playit.gg UDP Tunnel, public IP:port,
/// or Local Wi-Fi / LAN UDP + TCP networking.
/// </summary>
public partial class PigMultiplayerController : MonoBehaviour
{
    public static PigMultiplayerController Instance { get; private set; }

    public enum NetworkStatus
    {
        Offline,
        Connecting,
        Online
    }

    [System.Serializable]
    public class NetworkPlayerEntry
    {
        public ushort index;
        public string name;
        public bool isHost;
        public bool isReady;
        public string skinPath;
        public int teamId;
        public PigFighter spawnedFighter;
    }

    [Header("Network Status")]
    public NetworkStatus status = NetworkStatus.Offline;
    public string statusMessage = "Offline";
    public string localPlayerName = "Pig_Warrior";
    public bool isMatchmakingActive = false;

    [Header("Direct IP / Local LAN Transport")]
    public const int PLAYIT_TUNNEL_PORT = 56599;
    public const int DEFAULT_DIRECT_IP_PORT = 20000;
    public const int DEFAULT_P2P_PORT = 20000;
    public const int DIRECT_UDP_PORT = 20000;
    public const int FALLBACK_DIRECT_IP_PORT = 20001;

    // All local UDP ports bound simultaneously on the Host for LAN / Direct IP connections
    private static readonly int[] HOST_UDP_PORTS = new int[] { 56599, 20000, 20001, 7777, 19132, 25565, 27015, 8080 };

    public bool isDirectIpHost = false;
    public bool isDirectIpClient = false;
    public bool isDirectIpConnecting = false;
    public bool isUdpClientMode = false;
    public int activeDirectIpPort = PLAYIT_TUNNEL_PORT;
    public int customHostLocalPort = PLAYIT_TUNNEL_PORT;
    public int totalUdpPacketsReceived = 0;
    public string connectedHostIp = "";
    public string detectedLanIp = "127.0.0.1";
    public string detectedVpnIp = "";
    public string detectedPublicIp = "";
    public string lastJoinIpInput = "";
    private ushort localDirectIpIndex = 0;
    private ushort nextDirectIpUserIndex = 1;
    private int lastLaunchedMatchSeed = -1;
    private float lastMatchStartTime = -999f;
    private float lobbyRosterBroadcastTimer = 0f;

    private TcpListener directIpListenerPrimary;
    private TcpListener directIpListenerFallback;
    private TcpClient directIpClientSocket;
    private Thread directIpAcceptThreadPrimary;
    private Thread directIpAcceptThreadFallback;
    private Thread directIpClientReadThread;

    private readonly List<UdpClient> hostUdpListeners = new List<UdpClient>();
    private readonly List<Thread> hostUdpThreads = new List<Thread>();
    private UdpClient directIpClientUdpSocket;
    private IPEndPoint directIpClientServerEndpoint;

    private volatile bool directIpRunning = false;

    // Incremented on every StopDirectIp so background threads from a previous host/join session exit
    // instead of spinning on closed sockets or tearing down the new session.
    private int netSession = 0;
    private int CurrentSession => Volatile.Read(ref netSession);
    private bool IsSessionAlive(int session) => directIpRunning && session == Volatile.Read(ref netSession);

    private class DirectIpClientConnection
    {
        public ushort userIndex;
        public string playerName;
        public bool isUdp;
        public TcpClient client;
        public NetworkStream stream;
        public IPEndPoint udpEndPoint;
        public UdpClient udpListener;
        public long lastPacketTicks;
        public Thread readThread;
        public readonly object writeLock = new object();
        public volatile bool posBatchCapable;   // announced "s:caps" posbatch in SYS_CONNECT
    }

    private readonly List<DirectIpClientConnection> directIpClients = new List<DirectIpClientConnection>();
    private readonly object directIpClientsLock = new object();

    private struct QueuedDirectPacket
    {
        public ushort fromUser;
        public string procName;
        public Dictionary<string, string> fields;
    }

    private readonly ConcurrentQueue<QueuedDirectPacket> mainThreadPacketQueue = new ConcurrentQueue<QueuedDirectPacket>();
    private readonly ConcurrentQueue<Action> mainThreadActions = new ConcurrentQueue<Action>();
    private readonly Dictionary<string, RemoteProcedure> registeredRpcs = new Dictionary<string, RemoteProcedure>(StringComparer.Ordinal);

    [Header("Room & Lobby")]
    public string currentRoomName = "";
    public string currentInviteCode = "";
    public BattlePartyMode roomPartyMode = BattlePartyMode.Solo;
    public bool roomFillAi = true;
    public bool isLocalReady = false;
    [NonSerialized] public List<Room> availableRooms = new List<Room>();
    public List<NetworkPlayerEntry> lobbyPlayers = new List<NetworkPlayerEntry>();

    [Header("In-Match Replication")]
    public bool isInMatch = false;
    private float posSyncTimer = 0f;
    private const float POS_SYNC_INTERVAL = 0.045f; // ~22 updates/sec

    [Header("Unity Relay Transport (Zero Port-Forwarding / Works Anywhere)")]
    public const string PREF_LAST_RELAY_CODE = "PigRoyale_LastRelayCode";
    public bool isRelayHost = false;
    public bool isRelayClient = false;
    public bool isRelayConnecting = false;
    public string relayJoinCode = "";
    public string lastRelayJoinCodeInput = "";
    private NetworkDriver relayDriver;
    // Large packets (the lobby roster and match start carry every player) go through a fragmentation pipeline:
    // Relay's plain pipeline only fits ~1400 bytes, and a 50-player roster is bigger than that
    private NetworkPipeline relayFragmentedPipeline;
    private const int RELAY_PLAIN_PACKET_LIMIT = 1000;
    private const int RELAY_FRAGMENTED_CAPACITY = 16 * 1024;
    private Allocation relayAllocation;
    private JoinAllocation relayJoinAllocation;
    private NetworkConnection relayClientConnection;
    private readonly List<NetworkConnection> relayConnections = new List<NetworkConnection>();
    private readonly Dictionary<NetworkConnection, RelayClientConnectionInfo> relayClientMap = new Dictionary<NetworkConnection, RelayClientConnectionInfo>();
    private float relayClientPingTimer = 0f;
    private float relayConnectSendTimer = 0f;
    private bool relayClientSentInitialConnect = false;
    private int mainUnityThreadId = -1;

    private class RelayClientConnectionInfo
    {
        public NetworkConnection connection;
        public ushort userIndex;
        public string playerName;
        public long lastPacketTicks;
        public bool posBatchCapable;            // announced "s:caps" posbatch in SYS_CONNECT
    }

    [Header("Batched Position Relay (big human lobbies)")]
    [Tooltip("Host only: use the batched, distance-tiered position relay even with 4 or fewer humans (for testing).")]
    public bool forceBatchedPosRelay = false;
    private const int POS_BATCH_MIN_HUMANS = 5;          // below this the host forwards every PR_PosSync as before
    private const int POS_BATCH_MAX_CHARS = 540;          // ~760 bytes on the wire, under the plain Relay pipeline limit
    private const string NET_CAPS_POS_BATCH = "posbatch";
    private volatile bool posBatchRelayActive = false;    // read by the UDP/TCP forwarding threads
    private int posBatchTick = 0;

    private class HostPosState
    {
        public Vector3 pos;
        public float ry, rx, hp, dhp, shield, bubble;
        public float ap;   // crosshair aim pitch (deg, + = up)
        public int shieldSequence;
        public int flags;
        public int seq;
    }

    private struct PosPairSent
    {
        public int seq;
        public int flags;
        public float hp;
        public int tick;
    }

    private readonly Dictionary<ushort, HostPosState> hostPosStates = new Dictionary<ushort, HostPosState>();
    private readonly Dictionary<uint, PosPairSent> hostPosPairSent = new Dictionary<uint, PosPairSent>();
    private readonly List<ushort> posBatchReceivers = new List<ushort>(64);

    [Header("Offline / Local Lobby Fallback")]
    public bool isLocalOfflineRoom = false;

    public bool IsRelayActive => isRelayHost || isRelayClient;
    public bool IsDirectIpActive => isDirectIpHost || isDirectIpClient || isRelayHost || isRelayClient;
    public bool IsCloudReady => true;
    public bool IsConnected => IsDirectIpActive;
    public bool InRoom => IsDirectIpActive || isLocalOfflineRoom;
    public bool IsHost => isDirectIpHost || isRelayHost || (!isDirectIpClient && !isRelayClient && isLocalOfflineRoom);
    public ushort LocalUserIndex => IsDirectIpActive ? localDirectIpIndex : (ushort)0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoInit()
    {
        if (Instance != null) return;

        GameObject netObj = new GameObject("PigMultiplayerController");
        DontDestroyOnLoad(netObj);
        Instance = netObj.AddComponent<PigMultiplayerController>();
    }

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        mainUnityThreadId = Thread.CurrentThread.ManagedThreadId;

        // CRITICAL: Keep Playit.gg UDP sockets, heartbeats, and RPC packets running when alt-tabbed!
        Application.runInBackground = true;
        lastRelayJoinCodeInput = PlayerPrefs.GetString(PREF_LAST_RELAY_CODE, "").Trim();

        string savedNick = PlayerPrefs.GetString("PigRoyale_Nick", "");
        if (string.IsNullOrEmpty(savedNick))
        {
            int randSuffix = UnityEngine.Random.Range(100, 999);
            savedNick = "PigCommander_" + randSuffix;
            PlayerPrefs.SetString("PigRoyale_Nick", savedNick);
            PlayerPrefs.Save();
        }
        localPlayerName = savedNick;

        string savedFriendIp = PlayerPrefs.GetString("PigRoyale_LastFriendIp", "").Trim();
        if (savedFriendIp.Contains("147.185.221.214") || savedFriendIp.IndexOf("ambulance-purchaser", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            savedFriendIp = "";
            PlayerPrefs.SetString("PigRoyale_LastFriendIp", "");
            PlayerPrefs.Save();
        }
        lastJoinIpInput = savedFriendIp;

        // Register all core RPCs immediately into our native UDP/TCP dispatch table
        RegisterCoreRpcs();
        RefreshLocalIpAddresses();
        PigLanDiscovery.StartListening();
    }

    private void RegisterCoreRpcs()
    {
        RegisterRpc("PR_StartMatch", OnRpcStartMatch);
        RegisterRpc("PR_PosSync", OnRpcPosSync);
        RegisterRpc("PR_AiBatchSync", OnRpcAiBatchSync);
        RegisterRpc("PR_PosBatch", OnRpcPosBatch);
        RegisterRpc("PR_BusJump", OnRpcBusJump);
        RegisterRpc("PR_ChestOpened", OnRpcChestOpened);
        RegisterInventoryRpcs();
        RegisterBlockRpcs();
        RegisterShotRpcs();
        RegisterRpc("PR_Tackle", OnRpcTackle);
        RegisterRpc("PR_Ability", OnRpcAbility);
        RegisterRpc("PR_TakeDamage", OnRpcTakeDamage);
        RegisterRpc("PR_Eliminated", OnRpcEliminated);
        RegisterRpc("PR_MarkReady", OnRpcMarkReady);
        RegisterRpc("PR_PlayerSkin", OnRpcPlayerSkin);
        RegisterRpc("PR_ReturnToLobby", OnRpcReturnToLobby);
        RegisterRpc("PR_MatchEnded", OnRpcMatchEnded);
        RegisterRpc("PR_UltStrike", OnRpcUltStrike);
        RegisterRpc("PR_Downed", OnRpcDowned);
        RegisterRpc("PR_Revive", OnRpcRevive);
        RegisterRpc("PR_Ping", OnRpcPing);

        if (PigLiveUpdater.Instance != null)
        {
            PigLiveUpdater.Instance.TryRegisterAlterunaRpcs();
        }
    }

    private void Start()
    {
        RegisterCoreRpcs();
        status = NetworkStatus.Online;
        statusMessage = $"P2P Ready • Your IP: {GetPrimaryShareIp()}:{DEFAULT_DIRECT_IP_PORT}";
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            StopDirectIp();
            PigLanDiscovery.StopListening();
        }
    }

    private void OnApplicationQuit()
    {
        StopDirectIp();
        PigLanDiscovery.StopListening();
    }

    public const string ALTERUNA_APP_ID = "a0573b06-0680-41fc-9e07-81f5f977c6c3";

    #region Local, VPN & Public IP Detection (Fixed for macOS Mono + Windows)

    public void RefreshLocalIpAddresses()
    {
        detectedLanIp = "127.0.0.1";
        detectedVpnIp = "";

        // 1. Primary OS routing table probe (works on macOS, Windows, and Linux)
        try
        {
            using (Socket probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                probe.Connect("8.8.8.8", 65530);
                if (probe.LocalEndPoint is IPEndPoint localEp)
                {
                    string routeIp = localEp.Address.ToString();
                    if (!string.IsNullOrEmpty(routeIp) && !routeIp.StartsWith("127."))
                    {
                        detectedLanIp = routeIp;
                    }
                }
            }
        }
        catch {}

        // 2. Scan all NetworkInterfaces (Note: on macOS Mono, active Wi-Fi interfaces report OperationalStatus.Unknown!)
        try
        {
            NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (NetworkInterface ni in interfaces)
            {
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.OperationalStatus != OperationalStatus.Up &&
                    ni.OperationalStatus != OperationalStatus.Unknown)
                    continue;

                IPInterfaceProperties props = ni.GetIPProperties();
                if (props == null) continue;

                foreach (UnicastIPAddressInformation addr in props.UnicastAddresses)
                {
                    if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = addr.Address.ToString();
                    if (string.IsNullOrEmpty(ip) || ip.StartsWith("127.") || ip.StartsWith("169.254.")) continue;

                    string desc = ((ni.Name ?? "") + " " + (ni.Description ?? "")).ToLowerInvariant();
                    if (ip.StartsWith("26.") || ip.StartsWith("25.") || ip.StartsWith("100.") ||
                        desc.Contains("radmin") || desc.Contains("hamachi") || desc.Contains("tailscale") ||
                        desc.Contains("zerotier") || desc.Contains("zt") || desc.Contains("tap") || desc.Contains("vpn"))
                    {
                        if (string.IsNullOrEmpty(detectedVpnIp))
                            detectedVpnIp = ip;
                    }
                    else if (ip.StartsWith("192.168.") || ip.StartsWith("10.") || ip.StartsWith("172."))
                    {
                        if (detectedLanIp == "127.0.0.1" || ip.StartsWith("192.168."))
                            detectedLanIp = ip;
                    }
                }
            }
        }
        catch {}
    }

    public string GetPrimaryShareIp()
    {
        if (!string.IsNullOrEmpty(detectedVpnIp)) return detectedVpnIp;
        return detectedLanIp;
    }

    public string GetLanShareIp()
    {
        if (detectedLanIp == "127.0.0.1") RefreshLocalIpAddresses();
        return detectedLanIp;
    }

    public string GetPublicShareIp()
    {
        return GetPrimaryShareIp();
    }

    public string GetVpnShareIp()
    {
        return detectedVpnIp;
    }

    public string GetIpDisplaySummary()
    {
        return $"LAN: {GetLanShareIp()}:{activeDirectIpPort}";
    }

    #endregion

    #region Unified RPC Registration & Dispatch

    public void RegisterRpc(string name, RemoteProcedure callback)
    {
        if (string.IsNullOrEmpty(name) || callback == null) return;
        registeredRpcs[name] = callback;
    }

    public void InvokeRpc(string name, ushort targetUser, ProcedureParameters p, Dictionary<string, string> rawFields = null)
    {
        if (IsDirectIpActive)
        {
            Dictionary<string, string> fields = rawFields ?? ExtractFieldsFromParameters(name, p);
            SendDirectIpRpcPacket(name, LocalUserIndex, targetUser, fields);
        }
    }

    private Dictionary<string, string> ExtractFieldsFromParameters(string procName, ProcedureParameters p)
    {
        Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.Ordinal);
        if (p == null) return dict;

        string[] intKeys = { "seed", "mode", "user", "u", "ab", "t", "a", "v", "ver", "gzSize", "clientUser", "idx", "tot", "winTeam", "dc", "isq", "sq" };
        string[] floatKeys = { "busAngle", "px", "py", "pz", "ry", "rx", "hp", "d", "kx", "ky", "kz", "f", "dhp", "isp", "ibb", "ap", "ay" };
        string[] boolKeys = { "fillAi", "ready", "sky", "tac", "ram", "inMatch", "down", "ride", "ff", "spr", "sld", "blk", "gbk" };
        string[] strKeys = { "name", "skin", "att", "hash", "cfg", "data", "roster", "aiBatch", "posBatch", "winner", "hostIp" };

        for (int i = 0; i < intKeys.Length; i++)
        {
            string k = intKeys[i];
            if (p.Get(k, out int val) && val != 0) dict["i:" + k] = val.ToString();
            else if (p.Get(k, out int zeroVal)) dict["i:" + k] = zeroVal.ToString();
        }
        for (int i = 0; i < floatKeys.Length; i++)
        {
            string k = floatKeys[i];
            if (p.Get(k, out float val)) dict["f:" + k] = val.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
        for (int i = 0; i < boolKeys.Length; i++)
        {
            string k = boolKeys[i];
            if (p.Get(k, out bool val)) dict["b:" + k] = val ? "1" : "0";
        }
        for (int i = 0; i < strKeys.Length; i++)
        {
            string k = strKeys[i];
            if (p.Get(k, out string val) && val != null) dict["s:" + k] = val;
        }
        return dict;
    }

    private ProcedureParameters BuildProcedureParameters(Dictionary<string, string> fields)
    {
        ProcedureParameters p = new ProcedureParameters();
        if (fields == null) return p;

        foreach (var kv in fields)
        {
            string key = kv.Key;
            string val = kv.Value ?? "";
            if (key.StartsWith("i:", StringComparison.Ordinal))
            {
                if (int.TryParse(val, out int iv)) p.Set(key.Substring(2), iv);
            }
            else if (key.StartsWith("f:", StringComparison.Ordinal))
            {
                if (float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fv))
                    p.Set(key.Substring(2), fv);
            }
            else if (key.StartsWith("b:", StringComparison.Ordinal))
            {
                p.Set(key.Substring(2), val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
            }
            else if (key.StartsWith("s:", StringComparison.Ordinal))
            {
                p.Set(key.Substring(2), val);
            }
            else
            {
                p.Set(key, val);
            }
        }
        return p;
    }

    #endregion

    #region Native UDP (Playit.gg Tunnel IPv4 + IPv6 Dual-Stack) & TCP Server + Client

    /// <summary>
    /// Binds BOTH IPv4 (0.0.0.0) and IPv6 ([::] / [::1]) UDP sockets for the given port
    /// with ExclusiveAddressUse=false and ReuseAddress=true set BEFORE Bind().
    /// This guarantees playit.exe on Windows (which forwards to 127.0.0.1 or [::1]) always reaches our server!
    /// </summary>
    private void TryBindHostUdpPort(int udpPort)
    {
        // 1. Bind IPv4 (0.0.0.0:udpPort)
        try
        {
            UdpClient ipv4Listener = new UdpClient(AddressFamily.InterNetwork);
            ipv4Listener.ExclusiveAddressUse = false;
            ipv4Listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            ConfigureUdpSocket(ipv4Listener);
            ipv4Listener.Client.Bind(new IPEndPoint(IPAddress.Any, udpPort));

            hostUdpListeners.Add(ipv4Listener);
            int session4 = CurrentSession;
            Thread t4 = new Thread(() => HostUdpReceiveLoop(ipv4Listener, session4))
            {
                IsBackground = true,
                Name = $"PigHostUdp4_{udpPort}"
            };
            hostUdpThreads.Add(t4);
            t4.Start();
        }
        catch (Exception ex4)
        {
            Debug.LogWarning($"[PigRoyale] IPv4 UDP port {udpPort} bind note: {ex4.Message}");
        }

        // 2. Bind IPv6 ([::]:udpPort) so if playit.exe forwards to localhost [::1]:udpPort on Windows, we catch it too!
        try
        {
            if (Socket.OSSupportsIPv6)
            {
                UdpClient ipv6Listener = new UdpClient(AddressFamily.InterNetworkV6);
                ipv6Listener.ExclusiveAddressUse = false;
                ipv6Listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                try { ipv6Listener.Client.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, true); } catch {}
                ConfigureUdpSocket(ipv6Listener);
                ipv6Listener.Client.Bind(new IPEndPoint(IPAddress.IPv6Any, udpPort));

                hostUdpListeners.Add(ipv6Listener);
                int session6 = CurrentSession;
                Thread t6 = new Thread(() => HostUdpReceiveLoop(ipv6Listener, session6))
                {
                    IsBackground = true,
                    Name = $"PigHostUdp6_{udpPort}"
                };
                hostUdpThreads.Add(t6);
                t6.Start();
            }
        }
        catch {}
    }

    public bool HostByIp(string roomName = "", BattlePartyMode mode = BattlePartyMode.Solo, bool fillAi = true, int port = DEFAULT_DIRECT_IP_PORT)
    {
        StopDirectIp();
        RegisterCoreRpcs();
        RefreshLocalIpAddresses();

        roomPartyMode = mode;
        roomFillAi = fillAi;
        currentRoomName = string.IsNullOrWhiteSpace(roomName) ? ($"{localPlayerName}'s Party") : roomName.Trim();

        try
        {
            directIpRunning = true;
            activeDirectIpPort = port > 0 ? port : DEFAULT_DIRECT_IP_PORT;
            currentInviteCode = $"{GetPrimaryShareIp()}:{activeDirectIpPort}";
            totalUdpPacketsReceived = 0;

            // Bind UDP across standard P2P game ports (20000, 56599, 20001, 7777, etc.)
            HashSet<int> udpPortsToBind = new HashSet<int>(HOST_UDP_PORTS);
            if (port > 0 && port <= 65535) udpPortsToBind.Add(port);
            if (customHostLocalPort > 0 && customHostLocalPort <= 65535) udpPortsToBind.Add(customHostLocalPort);

            foreach (int up in udpPortsToBind)
            {
                TryBindHostUdpPort(up);
            }

            // Also bind TCP ports 20000 and 56599 for local LAN fallback
            try
            {
                directIpListenerPrimary = new TcpListener(IPAddress.Any, DEFAULT_DIRECT_IP_PORT);
                directIpListenerPrimary.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                directIpListenerPrimary.Start();
                TcpListener primaryListener = directIpListenerPrimary;
                int primarySession = CurrentSession;
                directIpAcceptThreadPrimary = new Thread(() => AcceptDirectIpClientsLoop(primaryListener, primarySession))
                {
                    IsBackground = true,
                    Name = "PigDirectIpAccept_Primary"
                };
                directIpAcceptThreadPrimary.Start();
            }
            catch {}

            try
            {
                directIpListenerFallback = new TcpListener(IPAddress.Any, PLAYIT_TUNNEL_PORT);
                directIpListenerFallback.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                directIpListenerFallback.Start();
                TcpListener fallbackListener = directIpListenerFallback;
                int fallbackSession = CurrentSession;
                directIpAcceptThreadFallback = new Thread(() => AcceptDirectIpClientsLoop(fallbackListener, fallbackSession))
                {
                    IsBackground = true,
                    Name = "PigDirectIpAccept_PlayitPort"
                };
                directIpAcceptThreadFallback.Start();
            }
            catch {}

            isDirectIpHost = true;
            isDirectIpClient = false;
            isDirectIpConnecting = false;
            isLocalOfflineRoom = false;
            localDirectIpIndex = 0;
            nextDirectIpUserIndex = 1;
            isLocalReady = true;
            lobbyPlayers.Clear();

            status = NetworkStatus.Online;
            statusMessage = $"HOSTING P2P PARTY ON {GetPrimaryShareIp()}:{activeDirectIpPort}";

            RebuildLobbyPlayersList();
            PigLanDiscovery.StartBroadcasting(localPlayerName, currentRoomName, activeDirectIpPort, roomPartyMode, lobbyPlayers.Count);
            Debug.Log($"[PigRoyale] P2P Host started on {GetPrimaryShareIp()}:{activeDirectIpPort} (LAN: {GetLanShareIp()}:{activeDirectIpPort})");
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[PigRoyale] HostByIp failed: " + ex.Message);
            statusMessage = "Host Error: " + ex.Message;
            StopDirectIp();
            return false;
        }
    }

    /// <summary>
    /// Connects to any P2P Host by IP address (and optional port, default 20000 / 56599).
    /// </summary>
    public bool ConnectByIp(string ipAndOptionalPort)
    {
        RegisterCoreRpcs();
        string cleaned = (ipAndOptionalPort ?? "").Trim();
        if (cleaned.StartsWith("udp ", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned.Substring(4).Trim();
        if (cleaned.StartsWith("udp://", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned.Substring(6).Trim();
        int spaceIdx = cleaned.IndexOf(' ');
        if (spaceIdx > 0)
            cleaned = cleaned.Substring(0, spaceIdx).Trim();

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            statusMessage = "Enter a Host IP address to join!";
            return false;
        }

        PlayerPrefs.SetString("PigRoyale_LastFriendIp", cleaned);
        PlayerPrefs.Save();
        lastJoinIpInput = cleaned;

        string hostIp = cleaned;
        int targetPort = DEFAULT_DIRECT_IP_PORT;
        bool explicitPort = false;

        int colonIdx = cleaned.IndexOf(':');
        if (colonIdx > 0)
        {
            hostIp = cleaned.Substring(0, colonIdx).Trim();
            if (int.TryParse(cleaned.Substring(colonIdx + 1).Trim(), out int parsedPort) && parsedPort > 0 && parsedPort <= 65535)
            {
                targetPort = parsedPort;
                explicitPort = true;
            }
        }

        if (string.Equals(hostIp, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            hostIp = "127.0.0.1";
        }

        // Stop any local host before connecting as a client!
        StopDirectIp();
        lobbyPlayers.Clear();

        cachedLocalSkinFileName = GetLocalEquippedSkinFileName();
        isDirectIpConnecting = true;
        isUdpClientMode = false;
        connectedHostIp = hostIp;
        activeDirectIpPort = targetPort;
        status = NetworkStatus.Connecting;
        statusMessage = $"Connecting to {hostIp}:{targetPort} (P2P)...";

        directIpRunning = true;
        int clientSession = CurrentSession;
        directIpClientReadThread = new Thread(() => ClientConnectAndReadLoop(hostIp, targetPort, explicitPort, clientSession))
        {
            IsBackground = true,
            Name = "PigDirectIpClient"
        };
        directIpClientReadThread.Start();
        return true;
    }

    private long lastHostPacketTicks = 0;
    private string cachedLocalSkinFileName = "";

    public string GetLocalEquippedSkinFileName()
    {
        if (MainMenu.Instance != null && MainMenu.Instance.skins != null &&
            MainMenu.Instance.equippedSkinIndex >= 0 && MainMenu.Instance.equippedSkinIndex < MainMenu.Instance.skins.Count)
        {
            cachedLocalSkinFileName = Path.GetFileName((MainMenu.Instance.skins[MainMenu.Instance.equippedSkinIndex].filePath ?? "").Replace('\\', '/'));
            return cachedLocalSkinFileName;
        }
        if (string.IsNullOrEmpty(cachedLocalSkinFileName))
        {
            try { cachedLocalSkinFileName = PlayerPrefs.GetString("PigGame_EquippedSkin", ""); } catch {}
        }
        return cachedLocalSkinFileName ?? "";
    }

    // ==================== UNITY RELAY TRANSPORT (STEPS 1-5) ====================

    public async Task<bool> InitializeUgsIfNeeded()
    {
        try
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                status = NetworkStatus.Connecting;
                statusMessage = "Initializing Unity Gaming Services...";
                await UnityServices.InitializeAsync();
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                status = NetworkStatus.Connecting;
                statusMessage = "Signing into Unity Relay...";
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[PigRoyale] UGS / Relay initialization failed: " + ex.Message);
            status = NetworkStatus.Offline;
            statusMessage = "Relay Init Failed: " + ex.Message;
            return false;
        }
    }

    // maxPlayers = Relay connections besides the host (Unity Relay allows up to 100 per allocation)
    public async Task<string> HostViaRelay(string roomName, BattlePartyMode mode, bool fillAi, int maxPlayers = PigGame.MAX_MATCH_PLAYERS - 1)
    {
        roomPartyMode = mode;
        roomFillAi = fillAi;
        currentRoomName = string.IsNullOrWhiteSpace(roomName) ? ($@"{localPlayerName}'s Party") : roomName.Trim();
        return await HostViaRelay(maxPlayers);
    }

    public async Task<string> HostViaRelay(int maxPlayers = PigGame.MAX_MATCH_PLAYERS - 1)
    {
        StopDirectIp();
        RegisterCoreRpcs();

        if (string.IsNullOrWhiteSpace(currentRoomName))
        {
            currentRoomName = $"{localPlayerName}'s Party";
        }

        isRelayConnecting = true;
        status = NetworkStatus.Connecting;
        statusMessage = "Allocating Unity Relay Server...";

        if (!await InitializeUgsIfNeeded())
        {
            isRelayConnecting = false;
            return null;
        }

        try
        {
            int clampedMax = Mathf.Clamp(maxPlayers, 1, PigGame.MAX_MATCH_PLAYERS - 1);
            relayAllocation = await RelayService.Instance.CreateAllocationAsync(clampedMax);
            relayJoinCode = await RelayService.Instance.GetJoinCodeAsync(relayAllocation.AllocationId);

            RelayServerData relayServerData;
            try
            {
                relayServerData = relayAllocation.ToRelayServerData("dtls");
            }
            catch
            {
                relayServerData = relayAllocation.ToRelayServerData("udp");
            }

            var settings = new NetworkSettings();
            settings.WithRelayParameters(ref relayServerData);
            Unity.Networking.Transport.Utilities.FragmentationStageParameterExtensions.WithFragmentationStageParameters(ref settings, RELAY_FRAGMENTED_CAPACITY);

            relayDriver = NetworkDriver.Create(settings);
            relayFragmentedPipeline = relayDriver.CreatePipeline(typeof(FragmentationPipelineStage));
            if (relayDriver.Bind(NetworkEndpoint.AnyIpv4) != 0)
            {
                throw new Exception("Relay NetworkDriver failed to bind local socket.");
            }
            if (relayDriver.Listen() != 0)
            {
                throw new Exception("Relay NetworkDriver failed to enter Listen state.");
            }

            isRelayHost = true;
            isRelayClient = false;
            isRelayConnecting = false;
            isDirectIpHost = false;
            isDirectIpClient = false;
            isDirectIpConnecting = false;
            isLocalOfflineRoom = false;
            localDirectIpIndex = 0;
            nextDirectIpUserIndex = 1;
            isLocalReady = true;
            currentInviteCode = relayJoinCode;
            totalUdpPacketsReceived = 0;
            relayConnections.Clear();
            relayClientMap.Clear();
            lobbyPlayers.Clear();

            status = NetworkStatus.Online;
            statusMessage = $"HOSTING VIA RELAY • CODE: {relayJoinCode}";

            RebuildLobbyPlayersList();
            Debug.Log($"[PigRoyale] Relay Host started! Join Code: {relayJoinCode}");
            return relayJoinCode;
        }
        catch (Exception ex)
        {
            Debug.LogError("[PigRoyale] HostViaRelay failed: " + ex.Message);
            StopDirectIp();
            status = NetworkStatus.Offline;
            statusMessage = "Relay Host Failed: " + ex.Message;
            return null;
        }
    }

    public async Task<bool> JoinViaRelay(string joinCode)
    {
        string cleanCode = (joinCode ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(cleanCode))
        {
            statusMessage = "Please enter a valid Relay Join Code.";
            return false;
        }

        StopDirectIp();
        RegisterCoreRpcs();

        lastRelayJoinCodeInput = cleanCode;
        PlayerPrefs.SetString(PREF_LAST_RELAY_CODE, cleanCode);
        PlayerPrefs.Save();

        isRelayConnecting = true;
        status = NetworkStatus.Connecting;
        statusMessage = $"Joining Relay Code {cleanCode}...";

        if (!await InitializeUgsIfNeeded())
        {
            isRelayConnecting = false;
            return false;
        }

        try
        {
            relayJoinAllocation = await RelayService.Instance.JoinAllocationAsync(cleanCode);

            RelayServerData relayServerData;
            try
            {
                relayServerData = relayJoinAllocation.ToRelayServerData("dtls");
            }
            catch
            {
                relayServerData = relayJoinAllocation.ToRelayServerData("udp");
            }

            var settings = new NetworkSettings();
            settings.WithRelayParameters(ref relayServerData);
            Unity.Networking.Transport.Utilities.FragmentationStageParameterExtensions.WithFragmentationStageParameters(ref settings, RELAY_FRAGMENTED_CAPACITY);

            relayDriver = NetworkDriver.Create(settings);
            relayFragmentedPipeline = relayDriver.CreatePipeline(typeof(FragmentationPipelineStage)); // same pipeline order as the host
            if (relayDriver.Bind(NetworkEndpoint.AnyIpv4) != 0)
            {
                throw new Exception("Client Relay NetworkDriver failed to bind local socket.");
            }

            relayClientConnection = relayDriver.Connect(relayServerData.Endpoint);
            if (!relayClientConnection.IsCreated)
            {
                throw new Exception("Relay NetworkDriver.Connect returned an invalid connection.");
            }

            relayJoinCode = cleanCode;
            currentInviteCode = cleanCode;
            connectedHostIp = $"RELAY:{cleanCode}";
            isRelayClient = true;
            isRelayHost = false;
            isRelayConnecting = true;
            isDirectIpHost = false;
            isDirectIpClient = false;
            isDirectIpConnecting = false;
            isLocalOfflineRoom = false;
            relayClientSentInitialConnect = false;
            relayConnectSendTimer = 0f;
            relayClientPingTimer = 0f;
            Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);

            status = NetworkStatus.Connecting;
            statusMessage = $"Connecting to Relay Host ({cleanCode})...";
            Debug.Log($"[PigRoyale] Connecting to Relay Host with code {cleanCode}...");
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[PigRoyale] JoinViaRelay failed: " + ex.Message);
            StopDirectIp();
            status = NetworkStatus.Offline;
            statusMessage = "Relay Join Failed: " + ex.Message;
            return false;
        }
    }

    private static byte[] ReadBytesFromDataStream(ref DataStreamReader stream)
    {
        int length = stream.Length;
        if (length <= 0) return null;
        NativeArray<byte> nativeBuf = new NativeArray<byte>(length, Allocator.Temp);
        try
        {
            stream.ReadBytes(nativeBuf);
            return nativeBuf.ToArray();
        }
        finally
        {
            if (nativeBuf.IsCreated) nativeBuf.Dispose();
        }
    }

    private void SendRelayPacketToConnection(NetworkConnection conn, byte[] packet)
    {
        if (packet == null || packet.Length == 0) return;

        // Strictly enforce main-thread execution for all NetworkDriver operations
        if (mainUnityThreadId != -1 && Thread.CurrentThread.ManagedThreadId != mainUnityThreadId)
        {
            NetworkConnection capturedConn = conn;
            byte[] capturedPkt = packet;
            mainThreadActions.Enqueue(() => SendRelayPacketToConnection(capturedConn, capturedPkt));
            return;
        }

        if (!relayDriver.IsCreated || !conn.IsCreated) return;

        try
        {
            int res = packet.Length > RELAY_PLAIN_PACKET_LIMIT
                ? relayDriver.BeginSend(relayFragmentedPipeline, conn, out DataStreamWriter writer, packet.Length)
                : relayDriver.BeginSend(conn, out writer, packet.Length);
            if (res != 0)
            {
                Debug.LogWarning($"[PigRoyale] Relay could not send a {packet.Length}-byte packet (error {res})");
            }
            else
            {
                NativeArray<byte> nativeBuf = new NativeArray<byte>(packet, Allocator.Temp);
                try
                {
                    writer.WriteBytes(nativeBuf);
                }
                finally
                {
                    if (nativeBuf.IsCreated) nativeBuf.Dispose();
                }
                relayDriver.EndSend(writer);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigRoyale] SendRelayPacketToConnection warning: " + ex.Message);
        }
    }

    private void SendRelayClientConnectHandshake()
    {
        if (!relayDriver.IsCreated || !relayClientConnection.IsCreated) return;
        Dictionary<string, string> connectFields = new Dictionary<string, string>
        {
            ["s:name"] = localPlayerName,
            ["s:skin"] = GetLocalEquippedSkinFileName(),
            ["s:caps"] = NET_CAPS_POS_BATCH,
            [PigVersion.FieldKey] = PigVersion.NetProtocol.ToString(),
            ["s:dllHash"] = PigLiveUpdater.Instance != null ? (PigLiveUpdater.Instance.localDllHash ?? "") : ""
        };
        byte[] connectBytes = EncodeDirectIpPacket(0, 0, "SYS_CONNECT", connectFields);
        SendRelayPacketToConnection(relayClientConnection, connectBytes);
    }

    private RelayClientConnectionInfo EnsureRelayClientMapped(NetworkConnection conn, string incomingName, out bool isNewClient)
    {
        isNewClient = false;
        if (relayClientMap.TryGetValue(conn, out RelayClientConnectionInfo existing) && existing != null)
        {
            existing.connection = conn;
            existing.lastPacketTicks = DateTime.UtcNow.Ticks;
            if (!string.IsNullOrEmpty(incomingName))
            {
                existing.playerName = incomingName;
            }
            return existing;
        }

        ushort assignedIdx = nextDirectIpUserIndex++;
        var info = new RelayClientConnectionInfo
        {
            connection = conn,
            userIndex = assignedIdx,
            playerName = !string.IsNullOrEmpty(incomingName) ? incomingName : $"PigPlayer_{assignedIdx}",
            lastPacketTicks = DateTime.UtcNow.Ticks
        };
        relayClientMap[conn] = info;
        isNewClient = true;
        return info;
    }

    private void RegisterRelayClientInLobbyOnHost(RelayClientConnectionInfo info, string initialSkin, string clientDllHash)
    {
        if (!isRelayHost || info == null) return;

        if (!string.IsNullOrEmpty(info.playerName))
        {
            lobbyPlayers.RemoveAll(p => !p.isHost && p.index != info.userIndex && string.Equals(p.name, info.playerName, StringComparison.OrdinalIgnoreCase) && !IsUserIndexConnected(p.index));
        }

        NetworkPlayerEntry existing = lobbyPlayers.Find(p => p.index == info.userIndex);
        if (existing == null)
        {
            int slotIdx = lobbyPlayers.Count;
            lobbyPlayers.Add(new NetworkPlayerEntry
            {
                index = info.userIndex,
                name = info.playerName,
                isHost = false,
                isReady = false,
                teamId = (roomPartyMode == BattlePartyMode.Solo) ? (100 + info.userIndex) : ((roomPartyMode == BattlePartyMode.Duo) ? (slotIdx / 2) : (slotIdx / 4)),
                skinPath = initialSkin ?? ""
            });
            Debug.Log($"[PigRoyale] Player '{info.playerName}' joined via Relay (UserIndex={info.userIndex})");
        }
        else
        {
            if (!string.IsNullOrEmpty(info.playerName)) existing.name = info.playerName;
            if (!string.IsNullOrEmpty(initialSkin)) existing.skinPath = initialSkin;
        }

        Dictionary<string, string> welcome = new Dictionary<string, string>
        {
            ["i:assignedIndex"] = info.userIndex.ToString(),
            ["s:roomName"] = currentRoomName,
            ["i:mode"] = ((int)roomPartyMode).ToString(),
            ["b:fillAi"] = roomFillAi ? "1" : "0",
            [PigVersion.FieldKey] = PigVersion.NetProtocol.ToString()
        };
        SendRelayPacketToConnection(info.connection, EncodeDirectIpPacket(0, info.userIndex, "SYS_WELCOME", welcome));

        BroadcastDirectIpLobbyRoster();
        BroadcastLocalSkin();

        if (PigLiveUpdater.Instance != null)
        {
            PigLiveUpdater.Instance.OnClientJoinedHost(info.userIndex, clientDllHash);
        }
    }

    /// <summary>The Host (user 0) may speak for any fighter; anyone else only for their own pig.</summary>
    private static bool IsAuthorityForFighter(ushort fromUser, ushort fighterUserIndex)
    {
        return fromUser == 0 || fromUser == fighterUserIndex;
    }

    /// <summary>True while the Host still has a live Relay or Direct-IP connection for this user.</summary>
    private bool IsUserIndexConnected(ushort userIndex)
    {
        if (userIndex == 0) return true;
        foreach (var kv in relayClientMap)
        {
            if (kv.Value != null && kv.Value.userIndex == userIndex) return true;
        }
        lock (directIpClientsLock)
        {
            for (int i = 0; i < directIpClients.Count; i++)
            {
                if (directIpClients[i].userIndex == userIndex) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A player left (or was kicked / timed out) during a match: the Host eliminates their pig for everyone,
    /// otherwise it stays alive forever (only its owner applies storm damage) and the match can never end.
    /// </summary>
    private void EliminateFighterOfDepartedPlayer(ushort userIndex)
    {
        if (!isInMatch || !IsHost || PigGame.Instance == null || userIndex == 0) return;
        PigFighter f = PigGame.Instance.GetFighterByNetworkUserIndex(userIndex);
        if (f == null || f.isEliminated) return;
        f.lastAttacker = null;
        f.lastAttackerName = "";
        f.lastDamageCause = PigKillCause.Disconnected;
        f.EliminatePig(fromNetwork: false); // broadcasts PR_Eliminated from the Host
    }

    private void RemoveRelayClientConnection(NetworkConnection conn)
    {
        if (relayClientMap.TryGetValue(conn, out RelayClientConnectionInfo info) && info != null)
        {
            relayClientMap.Remove(conn);
            lobbyPlayers.RemoveAll(p => p.index == info.userIndex);
            EliminateFighterOfDepartedPlayer(info.userIndex);
            if (isRelayHost)
            {
                BroadcastDirectIpLobbyRoster();
            }
        }
    }

    private void HandleRelayHostReceivedBytes(NetworkConnection conn, byte[] bytes)
    {
        if (!DecodeDirectIpPacketFromBytes(bytes, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields))
            return;

        if (procName == "SYS_CLIENT_LEFT")
        {
            RemoveRelayClientConnection(conn);
            relayConnections.Remove(conn);
            try { relayDriver.Disconnect(conn); } catch {}
            return;
        }

        string incomingName = (fields != null && fields.TryGetValue("s:name", out string n) && !string.IsNullOrEmpty(n)) ? n : null;
        RelayClientConnectionInfo info = EnsureRelayClientMapped(conn, incomingName, out bool isNewClient);
        fromUser = info.userIndex;

        if (isNewClient && procName != "SYS_CONNECT")
        {
            string dh0 = (fields != null && fields.TryGetValue("s:dllHash", out string d0)) ? d0 : "";
            RegisterRelayClientInLobbyOnHost(info, "", dh0);
        }

        if (procName == "SYS_CONNECT")
        {
            int relayClientProto = PigVersion.Parse(fields);
            if (relayClientProto != PigVersion.NetProtocol)
            {
                Debug.LogWarning($"[PigRoyale] Rejected '{info.playerName}': net protocol {relayClientProto} != {PigVersion.NetProtocol}");
                KickPlayerFromParty(info.userIndex, PigVersion.RejectPrefix + PigVersion.NetProtocol);
                return;
            }
            info.posBatchCapable = fields != null && fields.TryGetValue("s:caps", out string relayCaps) && relayCaps != null && relayCaps.Contains(NET_CAPS_POS_BATCH);
            string skinFromConnect = (fields != null && fields.TryGetValue("s:skin", out string sk)) ? sk : "";
            string hashFromConnect = (fields != null && fields.TryGetValue("s:dllHash", out string dh)) ? dh : "";
            RegisterRelayClientInLobbyOnHost(info, skinFromConnect, hashFromConnect);
            return;
        }

        if (procName == "SYS_PING")
        {
            byte[] pong = EncodeDirectIpPacket(0, info.userIndex, "SYS_PONG", null);
            SendRelayPacketToConnection(conn, pong);
            return;
        }

        // Relay to other clients
        bool relayAllowed = ShouldRelayClientPacket(procName);
        bool skipBatchedPos = posBatchRelayActive && procName == "PR_PosSync";
        if (relayAllowed && targetUser == (ushort)UserId.All)
        {
            byte[] relayBytes = EncodeDirectIpPacket(fromUser, targetUser, procName, fields);
            for (int i = 0; i < relayConnections.Count; i++)
            {
                NetworkConnection other = relayConnections[i];
                if (other.IsCreated && other != conn)
                {
                    if (skipBatchedPos && relayClientMap.TryGetValue(other, out RelayClientConnectionInfo otherInfo) && otherInfo != null && otherInfo.posBatchCapable) continue;
                    SendRelayPacketToConnection(other, relayBytes);
                }
            }
        }
        else if (relayAllowed && targetUser != 0)
        {
            byte[] relayBytes = EncodeDirectIpPacket(fromUser, targetUser, procName, fields);
            foreach (var kv in relayClientMap)
            {
                if (kv.Value != null && kv.Value.userIndex == targetUser && kv.Value.connection.IsCreated)
                {
                    SendRelayPacketToConnection(kv.Value.connection, relayBytes);
                    break;
                }
            }
        }

        // Enqueue into the existing mainThreadPacketQueue for Host RPC dispatch
        if (targetUser == (ushort)UserId.All || targetUser == 0)
        {
            mainThreadPacketQueue.Enqueue(new QueuedDirectPacket
            {
                fromUser = fromUser,
                procName = procName,
                fields = fields
            });
        }
    }

    private void PollRelayNetworkDriver()
    {
        if (!relayDriver.IsCreated) return;

        relayDriver.ScheduleUpdate().Complete();

        if (isRelayHost)
        {
            for (int i = relayConnections.Count - 1; i >= 0; i--)
            {
                if (!relayConnections[i].IsCreated)
                {
                    RemoveRelayClientConnection(relayConnections[i]);
                    relayConnections.RemoveAt(i);
                }
            }

            NetworkConnection incoming;
            while ((incoming = relayDriver.Accept()) != default)
            {
                relayConnections.Add(incoming);
                EnsureRelayClientMapped(incoming, null, out _);
                Debug.Log($"[PigRoyale] Relay Host accepted connection #{relayConnections.Count}");
            }

            for (int i = relayConnections.Count - 1; i >= 0; i--)
            {
                NetworkConnection conn = relayConnections[i];
                if (!conn.IsCreated) continue;

                NetworkEvent.Type cmd;
                while ((cmd = relayDriver.PopEventForConnection(conn, out DataStreamReader stream)) != NetworkEvent.Type.Empty)
                {
                    if (cmd == NetworkEvent.Type.Connect)
                    {
                        EnsureRelayClientMapped(conn, null, out _);
                    }
                    else if (cmd == NetworkEvent.Type.Data)
                    {
                        byte[] bytes = ReadBytesFromDataStream(ref stream);
                        if (bytes != null && bytes.Length > 0)
                        {
                            totalUdpPacketsReceived++;
                            HandleRelayHostReceivedBytes(conn, bytes);
                        }
                    }
                    else if (cmd == NetworkEvent.Type.Disconnect)
                    {
                        RemoveRelayClientConnection(conn);
                        relayConnections.RemoveAt(i);
                        break;
                    }
                }
            }
        }
        else if (isRelayClient)
        {
            if (!relayClientConnection.IsCreated) return;

            NetworkEvent.Type cmd;
            while ((cmd = relayDriver.PopEventForConnection(relayClientConnection, out DataStreamReader stream)) != NetworkEvent.Type.Empty)
            {
                if (cmd == NetworkEvent.Type.Connect)
                {
                    Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);
                    SendRelayClientConnectHandshake();
                    relayClientSentInitialConnect = true;
                    relayConnectSendTimer = 0f;
                }
                else if (cmd == NetworkEvent.Type.Data)
                {
                    byte[] bytes = ReadBytesFromDataStream(ref stream);
                    if (bytes != null && bytes.Length > 0)
                    {
                        totalUdpPacketsReceived++;
                        Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);
                        if (DecodeDirectIpPacketFromBytes(bytes, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields))
                        {
                            if (procName == "SYS_PONG" || procName == "SYS_PING")
                            {
                                continue;
                            }
                            mainThreadPacketQueue.Enqueue(new QueuedDirectPacket
                            {
                                fromUser = fromUser,
                                procName = procName,
                                fields = fields
                            });
                        }
                    }
                }
                else if (cmd == NetworkEvent.Type.Disconnect)
                {
                    relayClientConnection = default;
                    KickLocalClientBecauseHostLeft("Disconnected from Relay Host — returned to lobby");
                    return;
                }
            }

            if (isRelayConnecting && relayClientSentInitialConnect)
            {
                relayConnectSendTimer += Time.deltaTime;
                if (relayConnectSendTimer >= 0.85f)
                {
                    relayConnectSendTimer = 0f;
                    SendRelayClientConnectHandshake();
                }
            }
            else if (!isRelayConnecting)
            {
                relayClientPingTimer += Time.deltaTime;
                if (relayClientPingTimer >= 1.8f)
                {
                    relayClientPingTimer = 0f;
                    byte[] pBytes = EncodeDirectIpPacket(localDirectIpIndex, 0, "SYS_PING", null);
                    SendRelayPacketToConnection(relayClientConnection, pBytes);
                }
            }
        }
    }

    public void StopDirectIp()
    {
        Interlocked.Increment(ref netSession);

        // Tear down Relay session cleanly if active
        if (isRelayHost && relayDriver.IsCreated)
        {
            try
            {
                byte[] hostLeftPacket = EncodeDirectIpPacket(0, (ushort)UserId.All, "SYS_HOST_LEFT", null);
                for (int i = 0; i < relayConnections.Count; i++)
                {
                    if (relayConnections[i].IsCreated)
                    {
                        SendRelayPacketToConnection(relayConnections[i], hostLeftPacket);
                    }
                }
                relayDriver.ScheduleFlushSend().Complete();
            }
            catch {}
        }
        else if (isRelayClient && relayDriver.IsCreated && relayClientConnection.IsCreated)
        {
            try
            {
                byte[] clientLeftPacket = EncodeDirectIpPacket(localDirectIpIndex, 0, "SYS_CLIENT_LEFT", null);
                SendRelayPacketToConnection(relayClientConnection, clientLeftPacket);
                relayDriver.ScheduleFlushSend().Complete();
            }
            catch {}
        }

        if (relayDriver.IsCreated)
        {
            try { relayDriver.Dispose(); } catch {}
        }
        relayDriver = default;
        relayConnections.Clear();
        relayClientMap.Clear();
        relayClientConnection = default;
        relayAllocation = null;
        relayJoinAllocation = null;
        isRelayHost = false;
        isRelayClient = false;
        isRelayConnecting = false;
        relayClientSentInitialConnect = false;

        // If we are the Host and leaving/stopping, immediately notify all connected party members so they get kicked!
        if (isDirectIpHost)
        {
            try
            {
                byte[] hostLeftPacket = EncodeDirectIpPacket(0, (ushort)UserId.All, "SYS_HOST_LEFT", null);
                lock (directIpClientsLock)
                {
                    for (int burst = 0; burst < 3; burst++)
                    {
                        for (int i = 0; i < directIpClients.Count; i++)
                        {
                            SendDirectIpPacketToConnection(directIpClients[i], hostLeftPacket);
                        }
                    }
                }
            }
            catch {}
        }
        else if (isDirectIpClient)
        {
            // Notify the Host immediately that this client is leaving the party so no shadow/clone player remains!
            try
            {
                byte[] clientLeftPacket = EncodeDirectIpPacket(localDirectIpIndex, 0, "SYS_CLIENT_LEFT", null);
                for (int burst = 0; burst < 3; burst++)
                {
                    if (isUdpClientMode && directIpClientUdpSocket != null && directIpClientServerEndpoint != null)
                    {
                        directIpClientUdpSocket.Send(clientLeftPacket, clientLeftPacket.Length, directIpClientServerEndpoint);
                    }
                    else if (directIpClientSocket != null && directIpClientSocket.Connected)
                    {
                        NetworkStream s = directIpClientSocket.GetStream();
                        lock (directIpClientSocket)
                        {
                            s.Write(clientLeftPacket, 0, clientLeftPacket.Length);
                        }
                    }
                }
            }
            catch {}
        }

        directIpRunning = false;
        isDirectIpHost = false;
        isDirectIpClient = false;
        isDirectIpConnecting = false;
        isUdpClientMode = false;
        Interlocked.Exchange(ref lastHostPacketTicks, 0);

        try { directIpListenerPrimary?.Stop(); } catch {}
        try { directIpListenerFallback?.Stop(); } catch {}
        directIpListenerPrimary = null;
        directIpListenerFallback = null;

        for (int i = 0; i < hostUdpListeners.Count; i++)
        {
            try { hostUdpListeners[i]?.Close(); } catch {}
        }
        hostUdpListeners.Clear();
        hostUdpThreads.Clear();

        try { directIpClientSocket?.Close(); } catch {}
        directIpClientSocket = null;

        try { directIpClientUdpSocket?.Close(); } catch {}
        directIpClientUdpSocket = null;
        directIpClientServerEndpoint = null;

        lock (directIpClientsLock)
        {
            for (int i = 0; i < directIpClients.Count; i++)
            {
                try { directIpClients[i].client?.Close(); } catch {}
            }
            directIpClients.Clear();
        }

        PigLanDiscovery.StopBroadcasting();
    }

    private static void ConfigureUdpSocket(UdpClient client)
    {
        if (client == null) return;
        try
        {
            client.Client.ReceiveBufferSize = 256 * 1024;
            client.Client.SendBufferSize = 256 * 1024;
            try
            {
                const int SIO_UDP_CONNRESET = -1744830452;
                client.Client.IOControl((IOControlCode)SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
            }
            catch {}
        }
        catch {}
    }

    private void AcceptDirectIpClientsLoop(TcpListener listener, int session)
    {
        while (IsSessionAlive(session) && listener != null)
        {
            try
            {
                TcpClient client = listener.AcceptTcpClient();
                if (!IsSessionAlive(session))
                {
                    client.Close();
                    break;
                }

                client.NoDelay = true;
                client.ReceiveBufferSize = 65536;
                client.SendBufferSize = 65536;

                ushort assignedIdx;
                DirectIpClientConnection conn;
                lock (directIpClientsLock)
                {
                    assignedIdx = nextDirectIpUserIndex++;
                    conn = new DirectIpClientConnection
                    {
                        userIndex = assignedIdx,
                        playerName = $"PigPlayer_{assignedIdx}",
                        isUdp = false,
                        client = client,
                        stream = client.GetStream(),
                        lastPacketTicks = DateTime.UtcNow.Ticks
                    };
                    directIpClients.Add(conn);
                }

                conn.readThread = new Thread(() => HostReadFromTcpClientLoop(conn, session))
                {
                    IsBackground = true,
                    Name = $"PigDirectIpHostTcp_{assignedIdx}"
                };
                conn.readThread.Start();

                mainThreadActions.Enqueue(() => { if (session == CurrentSession) OnDirectIpClientConnectedOnHost(conn); });
            }
            catch (ObjectDisposedException) { break; }
            catch (InvalidOperationException) { break; }
            catch
            {
                if (!IsSessionAlive(session)) break;
            }
        }
    }

    private void HostUdpReceiveLoop(UdpClient listener, int session)
    {
        IPEndPoint remoteEP = new IPEndPoint(
            listener.Client.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);

        while (IsSessionAlive(session) && listener != null)
        {
            try
            {
                byte[] bytes = listener.Receive(ref remoteEP);
                if (!IsSessionAlive(session)) break;
                if (bytes == null || bytes.Length == 0) continue;

                Interlocked.Increment(ref totalUdpPacketsReceived);

                if (DecodeDirectIpPacketFromBytes(bytes, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields))
                {
                    if (procName == "SYS_CLIENT_LEFT")
                    {
                        ushort leavingIdx = fromUser;
                        lock (directIpClientsLock)
                        {
                            var leavingConn = directIpClients.Find(c => c.isUdp && ((c.udpEndPoint != null && c.udpEndPoint.Equals(remoteEP)) || (leavingIdx > 0 && c.userIndex == leavingIdx)));
                            if (leavingConn != null)
                            {
                                leavingIdx = leavingConn.userIndex;
                                directIpClients.Remove(leavingConn);
                            }
                        }
                        if (leavingIdx > 0)
                        {
                            ushort removeIdx = leavingIdx;
                            mainThreadActions.Enqueue(() =>
                            {
                                if (isDirectIpHost && session == CurrentSession)
                                {
                                    lobbyPlayers.RemoveAll(p => p.index == removeIdx);
                                    EliminateFighterOfDepartedPlayer(removeIdx);
                                    BroadcastDirectIpLobbyRoster();
                                }
                            });
                        }
                        continue;
                    }

                    DirectIpClientConnection conn = null;
                    bool isNewClient = false;
                    string incomingName = (fields != null && fields.TryGetValue("s:name", out string n) && !string.IsNullOrEmpty(n))
                        ? n
                        : null;

                    lock (directIpClientsLock)
                    {
                        // 1. Match by exact UDP endpoint (Address + Port)
                        conn = directIpClients.Find(c => c.isUdp && c.udpEndPoint != null && c.udpEndPoint.Equals(remoteEP));

                        // 2. Match by assigned userIndex if client already has one and NAT rotated its port
                        if (conn == null && fromUser > 0 && procName != "SYS_CONNECT")
                        {
                            conn = directIpClients.Find(c => c.isUdp && c.userIndex == fromUser);
                            if (conn != null)
                            {
                                conn.udpEndPoint = new IPEndPoint(remoteEP.Address, remoteEP.Port);
                                conn.udpListener = listener;
                            }
                        }

                        // 3. Match by player name only on a SYS_CONNECT reconnect, and only to a connection that has gone silent,
                        //    so two different players with the same nickname never share one connection
                        if (conn == null && procName == "SYS_CONNECT" && !string.IsNullOrEmpty(incomingName))
                        {
                            long silentTicks = TimeSpan.FromSeconds(3).Ticks;
                            long nowTicksName = DateTime.UtcNow.Ticks;
                            conn = directIpClients.Find(c => c.isUdp && string.Equals(c.playerName, incomingName, StringComparison.OrdinalIgnoreCase)
                                && (nowTicksName - c.lastPacketTicks) > silentTicks);
                            if (conn != null)
                            {
                                conn.udpEndPoint = new IPEndPoint(remoteEP.Address, remoteEP.Port);
                                conn.udpListener = listener;
                            }
                        }

                        if (conn == null)
                        {
                            ushort assignedIdx = nextDirectIpUserIndex++;
                            conn = new DirectIpClientConnection
                            {
                                userIndex = assignedIdx,
                                playerName = !string.IsNullOrEmpty(incomingName) ? incomingName : $"PigPlayer_{assignedIdx}",
                                isUdp = true,
                                udpEndPoint = new IPEndPoint(remoteEP.Address, remoteEP.Port),
                                udpListener = listener,
                                lastPacketTicks = DateTime.UtcNow.Ticks
                            };
                            directIpClients.Add(conn);
                            isNewClient = true;
                        }
                        else
                        {
                            conn.lastPacketTicks = DateTime.UtcNow.Ticks;
                            conn.udpEndPoint = new IPEndPoint(remoteEP.Address, remoteEP.Port);
                            conn.udpListener = listener;
                            if (!string.IsNullOrEmpty(incomingName))
                            {
                                conn.playerName = incomingName;
                            }
                        }
                    }

                    // SYS_CONNECT registers the client below; only register here for other first packets
                    if (isNewClient && procName != "SYS_CONNECT")
                    {
                        string newClientDllHash = (fields != null && fields.TryGetValue("s:dllHash", out string dh0)) ? dh0 : "";
                        mainThreadActions.Enqueue(() => { if (session == CurrentSession) OnDirectIpClientConnectedOnHost(conn, "", newClientDllHash); });
                    }

                    fromUser = conn.userIndex;

                    if (procName == "SYS_CONNECT")
                    {
                        int udpClientProto = PigVersion.Parse(fields);
                        if (udpClientProto != PigVersion.NetProtocol)
                        {
                            ushort rejectIdx = conn.userIndex;
                            mainThreadActions.Enqueue(() =>
                            {
                                if (session != CurrentSession) return;
                                Debug.LogWarning($"[PigRoyale] Rejected client #{rejectIdx}: net protocol {udpClientProto} != {PigVersion.NetProtocol}");
                                KickPlayerFromParty(rejectIdx, PigVersion.RejectPrefix + PigVersion.NetProtocol);
                            });
                            continue;
                        }
                        conn.posBatchCapable = fields != null && fields.TryGetValue("s:caps", out string udpCaps) && udpCaps != null && udpCaps.Contains(NET_CAPS_POS_BATCH);
                        Dictionary<string, string> welcome = new Dictionary<string, string>
                        {
                            ["i:assignedIndex"] = conn.userIndex.ToString(),
                            ["s:roomName"] = currentRoomName,
                            ["i:mode"] = ((int)roomPartyMode).ToString(),
                            ["b:fillAi"] = roomFillAi ? "1" : "0",
            [PigVersion.FieldKey] = PigVersion.NetProtocol.ToString()
                        };
                        SendDirectIpPacketToConnection(conn, EncodeDirectIpPacket(0, conn.userIndex, "SYS_WELCOME", welcome));

                        string skinFromConnect = (fields != null && fields.TryGetValue("s:skin", out string sk)) ? sk : "";
                        string hashFromConnect = (fields != null && fields.TryGetValue("s:dllHash", out string dh)) ? dh : "";
                        mainThreadActions.Enqueue(() =>
                        {
                            if (session == CurrentSession) OnDirectIpClientConnectedOnHost(conn, skinFromConnect, hashFromConnect);
                        });
                        continue;
                    }

                    if (procName == "SYS_PING")
                    {
                        byte[] pong = EncodeDirectIpPacket(0, conn.userIndex, "SYS_PONG", null);
                        SendDirectIpPacketToConnection(conn, pong);
                        continue;
                    }

                    // Relay to other clients
                    bool relayAllowed = ShouldRelayClientPacket(procName);
                    if (relayAllowed && targetUser == (ushort)UserId.All)
                    {
                        byte[] relayBytes = EncodeDirectIpPacket(fromUser, targetUser, procName, fields);
                        bool skipBatchedPos = posBatchRelayActive && procName == "PR_PosSync";
                        lock (directIpClientsLock)
                        {
                            for (int i = 0; i < directIpClients.Count; i++)
                            {
                                var other = directIpClients[i];
                                if (other.userIndex != conn.userIndex)
                                {
                                    if (skipBatchedPos && other.posBatchCapable) continue;
                                    SendDirectIpPacketToConnection(other, relayBytes);
                                }
                            }
                        }
                    }
                    else if (relayAllowed && targetUser != 0)
                    {
                        byte[] relayBytes = EncodeDirectIpPacket(fromUser, targetUser, procName, fields);
                        lock (directIpClientsLock)
                        {
                            for (int i = 0; i < directIpClients.Count; i++)
                            {
                                var other = directIpClients[i];
                                if (other.userIndex == targetUser)
                                {
                                    SendDirectIpPacketToConnection(other, relayBytes);
                                    break;
                                }
                            }
                        }
                    }

                    // Queue for Host main thread
                    if (targetUser == (ushort)UserId.All || targetUser == 0)
                    {
                        mainThreadPacketQueue.Enqueue(new QueuedDirectPacket
                        {
                            fromUser = fromUser,
                            procName = procName,
                            fields = fields
                        });
                    }
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException sex)
            {
                if (!IsSessionAlive(session)) break;
                if (sex.SocketErrorCode == SocketError.ConnectionReset) continue;
                if (sex.SocketErrorCode == SocketError.Interrupted || sex.SocketErrorCode == SocketError.OperationAborted || sex.SocketErrorCode == SocketError.NotSocket) break;
            }
            catch (Exception ex)
            {
                if (!IsSessionAlive(session)) break;
                Debug.LogWarning("[PigRoyale] Host UDP receive warning: " + ex.Message);
            }
        }
    }

    private void OnDirectIpClientConnectedOnHost(DirectIpClientConnection conn, string initialSkin = "", string clientDllHash = "")
    {
        if (!isDirectIpHost || conn == null) return;

        // Remove any stale duplicate entry with the same playerName but a different index to prevent clone/shadow players!
        if (!string.IsNullOrEmpty(conn.playerName))
        {
            lobbyPlayers.RemoveAll(p => !p.isHost && p.index != conn.userIndex && string.Equals(p.name, conn.playerName, StringComparison.OrdinalIgnoreCase) && !IsUserIndexConnected(p.index));
        }

        NetworkPlayerEntry existing = lobbyPlayers.Find(p => p.index == conn.userIndex);
        if (existing == null)
        {
            int slotIdx = lobbyPlayers.Count;
            lobbyPlayers.Add(new NetworkPlayerEntry
            {
                index = conn.userIndex,
                name = conn.playerName,
                isHost = false,
                isReady = false,
                teamId = (roomPartyMode == BattlePartyMode.Solo) ? (100 + conn.userIndex) : ((roomPartyMode == BattlePartyMode.Duo) ? (slotIdx / 2) : (slotIdx / 4)),
                skinPath = initialSkin ?? ""
            });
            Debug.Log($"[PigRoyale] Player '{conn.playerName}' joined via {(conn.isUdp ? "UDP" : "TCP")} (UserIndex={conn.userIndex})");
        }
        else
        {
            if (!string.IsNullOrEmpty(conn.playerName)) existing.name = conn.playerName;
            if (!string.IsNullOrEmpty(initialSkin)) existing.skinPath = initialSkin;
        }

        Dictionary<string, string> welcome = new Dictionary<string, string>
        {
            ["i:assignedIndex"] = conn.userIndex.ToString(),
            ["s:roomName"] = currentRoomName,
            ["i:mode"] = ((int)roomPartyMode).ToString(),
            ["b:fillAi"] = roomFillAi ? "1" : "0",
            [PigVersion.FieldKey] = PigVersion.NetProtocol.ToString()
        };
        SendDirectIpPacketToConnection(conn, EncodeDirectIpPacket(0, conn.userIndex, "SYS_WELCOME", welcome));

        BroadcastDirectIpLobbyRoster();
        BroadcastLocalSkin();

        if (PigLiveUpdater.Instance != null)
        {
            PigLiveUpdater.Instance.OnClientJoinedHost(conn.userIndex, clientDllHash);
        }
    }

    private void HostReadFromTcpClientLoop(DirectIpClientConnection conn, int session)
    {
        try
        {
            byte[] lenBuf = new byte[4];
            while (IsSessionAlive(session) && conn.client != null && conn.client.Connected)
            {
                if (!ReadExactBytes(conn.stream, lenBuf, 4)) break;
                int msgLen = BitConverter.ToInt32(lenBuf, 0);
                if (msgLen <= 0 || msgLen > 4 * 1024 * 1024) break;

                byte[] payload = new byte[msgLen];
                if (!ReadExactBytes(conn.stream, payload, msgLen)) break;

                conn.lastPacketTicks = DateTime.UtcNow.Ticks;

                if (DecodeDirectIpPacket(payload, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields))
                {
                    fromUser = conn.userIndex;
                    if (procName == "SYS_CONNECT")
                        conn.posBatchCapable = fields != null && fields.TryGetValue("s:caps", out string tcpCaps) && tcpCaps != null && tcpCaps.Contains(NET_CAPS_POS_BATCH);

                    bool relayAllowed = ShouldRelayClientPacket(procName);
                    if (relayAllowed && targetUser == (ushort)UserId.All)
                    {
                        byte[] relayBytes = EncodeDirectIpPacket(fromUser, targetUser, procName, fields);
                        bool skipBatchedPos = posBatchRelayActive && procName == "PR_PosSync";
                        lock (directIpClientsLock)
                        {
                            for (int i = 0; i < directIpClients.Count; i++)
                            {
                                var other = directIpClients[i];
                                if (other.userIndex != conn.userIndex)
                                {
                                    if (skipBatchedPos && other.posBatchCapable) continue;
                                    SendDirectIpPacketToConnection(other, relayBytes);
                                }
                            }
                        }
                    }
                    else if (relayAllowed && targetUser != 0)
                    {
                        byte[] relayBytes = EncodeDirectIpPacket(fromUser, targetUser, procName, fields);
                        lock (directIpClientsLock)
                        {
                            for (int i = 0; i < directIpClients.Count; i++)
                            {
                                var other = directIpClients[i];
                                if (other.userIndex == targetUser)
                                {
                                    SendDirectIpPacketToConnection(other, relayBytes);
                                    break;
                                }
                            }
                        }
                    }

                    if (targetUser == (ushort)UserId.All || targetUser == 0)
                    {
                        mainThreadPacketQueue.Enqueue(new QueuedDirectPacket
                        {
                            fromUser = fromUser,
                            procName = procName,
                            fields = fields
                        });
                    }
                }
            }
        }
        catch {}
        finally
        {
            lock (directIpClientsLock)
            {
                directIpClients.Remove(conn);
            }
            try { conn.client?.Close(); } catch {}

            mainThreadActions.Enqueue(() =>
            {
                if (isDirectIpHost && session == CurrentSession)
                {
                    lobbyPlayers.RemoveAll(p => p.index == conn.userIndex);
                    EliminateFighterOfDepartedPlayer(conn.userIndex);
                    BroadcastDirectIpLobbyRoster();
                }
            });
        }
    }

    private void ClientConnectAndReadLoop(string hostIp, int port, bool explicitPort, int session)
    {
        bool isPlayitTunnel = hostIp.IndexOf("ply.gg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              hostIp.IndexOf("playit", StringComparison.OrdinalIgnoreCase) >= 0;

        List<IPEndPoint> candidateEndpoints = new List<IPEndPoint>();

        // 1. Resolve hostname or parse explicit IP
        try
        {
            if (IPAddress.TryParse(hostIp, out IPAddress parsed))
            {
                IPEndPoint ep = new IPEndPoint(parsed, port);
                if (!candidateEndpoints.Exists(x => x.Equals(ep)))
                    candidateEndpoints.Add(ep);
                if (!explicitPort)
                {
                    if (port != DEFAULT_DIRECT_IP_PORT)
                        candidateEndpoints.Add(new IPEndPoint(parsed, DEFAULT_DIRECT_IP_PORT));
                    if (port != PLAYIT_TUNNEL_PORT)
                        candidateEndpoints.Add(new IPEndPoint(parsed, PLAYIT_TUNNEL_PORT));
                }
            }
            else
            {
                try
                {
                    IPAddress[] resolved = Dns.GetHostAddresses(hostIp);
                    if (resolved != null)
                    {
                        for (int i = 0; i < resolved.Length; i++)
                        {
                            if (resolved[i].AddressFamily == AddressFamily.InterNetwork)
                            {
                                IPEndPoint ep = new IPEndPoint(resolved[i], port);
                                if (!candidateEndpoints.Exists(x => x.Equals(ep)))
                                    candidateEndpoints.Add(ep);
                            }
                        }
                    }
                }
                catch {}
            }
        }
        catch {}

        // 2. If the requested host is also advertising on LAN, try its advertised game port too.
        //    (Never add OTHER LAN hosts: the first one to answer would win and you'd join the wrong party.)
        var lanServers = PigLanDiscovery.GetActiveServers();
        for (int i = 0; i < lanServers.Count; i++)
        {
            if (!IPAddress.TryParse(lanServers[i].ipAddress, out IPAddress lanAddr)) continue;
            if (!candidateEndpoints.Exists(x => x.Address.Equals(lanAddr))) continue;
            IPEndPoint advertisedEp = new IPEndPoint(lanAddr, lanServers[i].port);
            if (!explicitPort && !candidateEndpoints.Exists(x => x.Equals(advertisedEp))) candidateEndpoints.Add(advertisedEp);
        }

        if (candidateEndpoints.Count == 0)
        {
            mainThreadActions.Enqueue(() =>
            {
                if (session != CurrentSession) return;
                isDirectIpConnecting = false;
                status = NetworkStatus.Offline;
                statusMessage = $"Could not resolve host {hostIp}";
            });
            return;
        }

        // 3. Try UDP connection across all candidate endpoints
        bool udpConnected = TryConnectUdpCandidates(candidateEndpoints, hostIp, session);
        if (udpConnected || !IsSessionAlive(session)) return;

        // 4. Fallback to TCP if on LAN
        if (!isPlayitTunnel)
        {
            TryConnectTcp(hostIp, port, explicitPort, session);
        }
        else
        {
            mainThreadActions.Enqueue(() =>
            {
                if (session != CurrentSession) return;
                isDirectIpConnecting = false;
                status = NetworkStatus.Offline;
                statusMessage = $"No reply from {hostIp}:{port}. Ensure the Host clicked START SERVER & their tunnel forwards UDP to a bound port (e.g. 56599 or 20000)!";
            });
        }
    }

    private bool TryConnectUdpCandidates(List<IPEndPoint> endpoints, string hostDisplay, int session)
    {
        UdpClient udpClient = null;
        try
        {
            udpClient = new UdpClient(0);
            ConfigureUdpSocket(udpClient);

            Dictionary<string, string> connectFields = new Dictionary<string, string>
            {
                ["s:name"] = localPlayerName ?? "PigPlayer",
                ["s:skin"] = cachedLocalSkinFileName ?? "",
                [PigVersion.FieldKey] = PigVersion.NetProtocol.ToString(),
            ["s:dllHash"] = PigLiveUpdater.Instance != null ? (PigLiveUpdater.Instance.localDllHash ?? "") : "",
                ["s:caps"] = NET_CAPS_POS_BATCH,
                ["s:ver"] = "3.0"
            };
            byte[] connectBytes = EncodeDirectIpPacket(0, 0, "SYS_CONNECT", connectFields);

            udpClient.Client.ReceiveTimeout = 800;

            int rounds = 8;
            byte[] recvBytes = null;
            IPEndPoint fromEP = new IPEndPoint(IPAddress.Any, 0);
            IPEndPoint succeededEP = endpoints[0];

            for (int r = 0; r < rounds; r++)
            {
                if (!IsSessionAlive(session)) { udpClient.Close(); return false; }
                int roundNum = r + 1;
                mainThreadActions.Enqueue(() =>
                {
                    if (session == CurrentSession) statusMessage = $"Connecting to {hostDisplay} via UDP (attempt {roundNum}/{rounds})...";
                });

                for (int e = 0; e < endpoints.Count; e++)
                {
                    try
                    {
                        udpClient.Send(connectBytes, connectBytes.Length, endpoints[e]);
                    }
                    catch {}
                }

                try
                {
                    recvBytes = udpClient.Receive(ref fromEP);
                    if (recvBytes != null && recvBytes.Length > 0)
                    {
                        succeededEP = new IPEndPoint(fromEP.Address, fromEP.Port);
                        break;
                    }
                }
                catch (SocketException sex)
                {
                    if (sex.SocketErrorCode == SocketError.TimedOut || sex.SocketErrorCode == SocketError.ConnectionReset)
                    {
                        continue;
                    }
                }
                catch {}
            }

            if (recvBytes == null || recvBytes.Length == 0)
            {
                udpClient.Close();
                return false;
            }

            if (!IsSessionAlive(session))
            {
                udpClient.Close();
                return false;
            }

            if (DecodeDirectIpPacketFromBytes(recvBytes, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields))
            {
                directIpClientUdpSocket = udpClient;
                directIpClientServerEndpoint = succeededEP;
                isUdpClientMode = true;
                connectedHostIp = succeededEP.Address.ToString();
                activeDirectIpPort = succeededEP.Port;
                Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);

                mainThreadPacketQueue.Enqueue(new QueuedDirectPacket
                {
                    fromUser = fromUser,
                    procName = procName,
                    fields = fields
                });

                RunUdpClientReceiveLoop(udpClient, succeededEP, session);
                return true;
            }
            else
            {
                udpClient.Close();
                return false;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigRoyale] UDP Connect exception: " + ex.Message);
            try { udpClient?.Close(); } catch {}
            return false;
        }
    }

    private void RunUdpClientReceiveLoop(UdpClient udpClient, IPEndPoint serverEP, int session)
    {
        udpClient.Client.ReceiveTimeout = 0;
        IPEndPoint remoteEP = new IPEndPoint(IPAddress.Any, 0);

        Thread pingThread = new Thread(() =>
        {
            while (IsSessionAlive(session))
            {
                try
                {
                    byte[] pBytes = EncodeDirectIpPacket(localDirectIpIndex, 0, "SYS_PING", null);
                    udpClient.Send(pBytes, pBytes.Length, serverEP);
                }
                catch {}
                Thread.Sleep(1800);
            }
        })
        {
            IsBackground = true,
            Name = "PigDirectIpUdp_Ping"
        };
        pingThread.Start();

        while (IsSessionAlive(session) && udpClient != null)
        {
            try
            {
                byte[] bytes = udpClient.Receive(ref remoteEP);
                if (!IsSessionAlive(session)) break;
                if (bytes == null || bytes.Length == 0) continue;

                Interlocked.Increment(ref totalUdpPacketsReceived);
                Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);

                if (DecodeDirectIpPacketFromBytes(bytes, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields))
                {
                    if (procName == "SYS_PONG" || procName == "SYS_PING")
                    {
                        continue;
                    }

                    mainThreadPacketQueue.Enqueue(new QueuedDirectPacket
                    {
                        fromUser = fromUser,
                        procName = procName,
                        fields = fields
                    });
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException sex)
            {
                if (!IsSessionAlive(session)) break;
                if (sex.SocketErrorCode == SocketError.ConnectionReset) continue;
                break;
            }
            catch (Exception ex)
            {
                if (!IsSessionAlive(session)) break;
                Debug.LogWarning("[PigRoyale] UDP Client receive closed: " + ex.Message);
                break;
            }
        }

        try { udpClient.Close(); } catch {}

        mainThreadActions.Enqueue(() =>
        {
            // Only tear down if this is still the active session (a newer join must not be killed by an old thread)
            if (session != CurrentSession) return;
            directIpClientUdpSocket = null;
            isUdpClientMode = false;
            if (isDirectIpClient || isDirectIpConnecting)
            {
                KickLocalClientBecauseHostLeft("Disconnected from Host — returned to lobby");
            }
        });
    }

    private void TryConnectTcp(string hostIp, int port, bool explicitPort, int session)
    {
        TcpClient client = null;
        int connectedPort = port;

        try
        {
            client = TryConnectTcpWithTimeout(hostIp, port, 2500);
            if (client == null && port != DEFAULT_DIRECT_IP_PORT)
            {
                connectedPort = DEFAULT_DIRECT_IP_PORT;
                client = TryConnectTcpWithTimeout(hostIp, DEFAULT_DIRECT_IP_PORT, 2500);
            }

            if (client == null || !client.Connected || !IsSessionAlive(session))
            {
                mainThreadActions.Enqueue(() =>
                {
                    if (session != CurrentSession) return;
                    isDirectIpConnecting = false;
                    status = NetworkStatus.Offline;
                    statusMessage = $"Could not reach {hostIp}:{port}. Ensure Host clicked START SERVER on the laptop!";
                });
                return;
            }

            client.NoDelay = true;
            client.ReceiveBufferSize = 65536;
            client.SendBufferSize = 65536;
            directIpClientSocket = client;
            activeDirectIpPort = connectedPort;
            Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);

            NetworkStream stream = client.GetStream();
            byte[] lenBuf = new byte[4];

            while (IsSessionAlive(session) && client.Connected)
            {
                if (!ReadExactBytes(stream, lenBuf, 4)) break;
                int msgLen = BitConverter.ToInt32(lenBuf, 0);
                if (msgLen <= 0 || msgLen > 4 * 1024 * 1024) break;

                byte[] payload = new byte[msgLen];
                if (!ReadExactBytes(stream, payload, msgLen)) break;

                Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);

                if (DecodeDirectIpPacket(payload, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields))
                {
                    mainThreadPacketQueue.Enqueue(new QueuedDirectPacket
                    {
                        fromUser = fromUser,
                        procName = procName,
                        fields = fields
                    });
                }
            }
        }
        catch {}
        finally
        {
            try { client?.Close(); } catch {}
            mainThreadActions.Enqueue(() =>
            {
                if (session != CurrentSession) return;
                if (isDirectIpClient || isDirectIpConnecting)
                {
                    KickLocalClientBecauseHostLeft("Host disconnected — returned to lobby");
                }
            });
        }
    }

    private TcpClient TryConnectTcpWithTimeout(string host, int port, int timeoutMs)
    {
        TcpClient client = new TcpClient();
        try
        {
            IAsyncResult ar = client.BeginConnect(host, port, null, null);
            bool signaled = ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(timeoutMs));
            if (!signaled)
            {
                try { client.Close(); } catch {}
                return null;
            }
            client.EndConnect(ar);
            return client;
        }
        catch
        {
            try { client.Close(); } catch {}
            return null;
        }
    }

    private static bool ReadExactBytes(NetworkStream stream, byte[] buffer, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(buffer, offset, count - offset);
            if (read <= 0) return false;
            offset += read;
        }
        return true;
    }

    private void SendDirectIpRpcPacket(string procName, ushort fromUser, ushort targetUser, Dictionary<string, string> fields)
    {
        byte[] packet = EncodeDirectIpPacket(fromUser, targetUser, procName, fields);
        if (isRelayHost)
        {
            if (targetUser == (ushort)UserId.All)
            {
                for (int i = 0; i < relayConnections.Count; i++)
                {
                    if (relayConnections[i].IsCreated)
                    {
                        SendRelayPacketToConnection(relayConnections[i], packet);
                    }
                }
            }
            else
            {
                foreach (var kv in relayClientMap)
                {
                    if (kv.Value != null && kv.Value.userIndex == targetUser && kv.Value.connection.IsCreated)
                    {
                        SendRelayPacketToConnection(kv.Value.connection, packet);
                        break;
                    }
                }
            }
        }
        else if (isRelayClient)
        {
            if (relayClientConnection.IsCreated)
            {
                SendRelayPacketToConnection(relayClientConnection, packet);
            }
        }
        else if (isDirectIpHost)
        {
            lock (directIpClientsLock)
            {
                for (int i = 0; i < directIpClients.Count; i++)
                {
                    var conn = directIpClients[i];
                    if (targetUser == (ushort)UserId.All || conn.userIndex == targetUser)
                    {
                        SendDirectIpPacketToConnection(conn, packet);
                    }
                }
            }
        }
        else if (isDirectIpClient)
        {
            if (isUdpClientMode && directIpClientUdpSocket != null && directIpClientServerEndpoint != null)
            {
                try
                {
                    directIpClientUdpSocket.Send(packet, packet.Length, directIpClientServerEndpoint);
                }
                catch {}
            }
            else if (directIpClientSocket != null && directIpClientSocket.Connected)
            {
                try
                {
                    NetworkStream s = directIpClientSocket.GetStream();
                    lock (directIpClientSocket)
                    {
                        s.Write(packet, 0, packet.Length);
                    }
                }
                catch {}
            }
        }
    }

    private void SendDirectIpPacketToConnection(DirectIpClientConnection conn, byte[] packet)
    {
        if (conn == null || packet == null) return;
        try
        {
            if (conn.isUdp)
            {
                if (conn.udpListener != null && conn.udpEndPoint != null)
                {
                    lock (conn.writeLock)
                    {
                        conn.udpListener.Send(packet, packet.Length, conn.udpEndPoint);
                    }
                }
            }
            else if (conn.stream != null && conn.client != null && conn.client.Connected)
            {
                lock (conn.writeLock)
                {
                    conn.stream.Write(packet, 0, packet.Length);
                }
            }
        }
        catch {}
    }

    private static bool DecodeDirectIpPacketFromBytes(byte[] data, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields)
    {
        fromUser = 0;
        targetUser = (ushort)UserId.All;
        procName = "";
        fields = new Dictionary<string, string>(StringComparer.Ordinal);

        if (data == null || data.Length == 0) return false;

        if (data.Length >= 4)
        {
            int len = BitConverter.ToInt32(data, 0);
            if (len == data.Length - 4)
            {
                byte[] payload = new byte[len];
                Buffer.BlockCopy(data, 4, payload, 0, len);
                return DecodeDirectIpPacket(payload, out fromUser, out targetUser, out procName, out fields);
            }
        }
        return DecodeDirectIpPacket(data, out fromUser, out targetUser, out procName, out fields);
    }

    private static byte[] EncodeDirectIpPacket(ushort fromUser, ushort targetUser, string procName, Dictionary<string, string> fields)
    {
        StringBuilder sb = new StringBuilder(128);
        sb.Append(fromUser).Append('\n');
        sb.Append(targetUser).Append('\n');
        sb.Append(procName ?? "").Append('\n');
        if (fields != null)
        {
            foreach (var kv in fields)
            {
                string k = (kv.Key ?? "").Replace("\n", "").Replace("=", "");
                string v = Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value ?? ""));
                sb.Append(k).Append('=').Append(v).Append('\n');
            }
        }

        byte[] payload = Encoding.UTF8.GetBytes(sb.ToString());
        byte[] framed = new byte[4 + payload.Length];
        byte[] lenBytes = BitConverter.GetBytes(payload.Length);
        Buffer.BlockCopy(lenBytes, 0, framed, 0, 4);
        Buffer.BlockCopy(payload, 0, framed, 4, payload.Length);
        return framed;
    }

    private static bool DecodeDirectIpPacket(byte[] payload, out ushort fromUser, out ushort targetUser, out string procName, out Dictionary<string, string> fields)
    {
        fromUser = 0;
        targetUser = (ushort)UserId.All;
        procName = "";
        fields = new Dictionary<string, string>(StringComparer.Ordinal);

        try
        {
            string text = Encoding.UTF8.GetString(payload);
            string[] lines = text.Split('\n');
            if (lines.Length < 3) return false;

            ushort.TryParse(lines[0], out fromUser);
            ushort.TryParse(lines[1], out targetUser);
            procName = lines[2];

            for (int i = 3; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq);
                string b64 = line.Substring(eq + 1);
                string val = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                fields[k] = val;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private string BuildLobbyRosterString()
    {
        // Deduplicate by index and name to prevent any shadow/clone entries
        HashSet<ushort> seenIdx = new HashSet<ushort>();
        HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = lobbyPlayers.Count - 1; i >= 0; i--)
        {
            var entry = lobbyPlayers[i];
            if (entry == null || !seenIdx.Add(entry.index) || (!entry.isHost && !string.IsNullOrEmpty(entry.name) && !seenNames.Add(entry.name)))
            {
                lobbyPlayers.RemoveAt(i);
            }
        }

        for (int i = 0; i < lobbyPlayers.Count; i++)
        {
            lobbyPlayers[i].teamId = (roomPartyMode == BattlePartyMode.Solo)
                ? (100 + lobbyPlayers[i].index)
                : ((roomPartyMode == BattlePartyMode.Duo) ? (i / 2) : (i / 4));
        }

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < lobbyPlayers.Count; i++)
        {
            var p = lobbyPlayers[i];
            string safeName = (p.name ?? "Player").Replace("|", "").Replace(";", "");
            string safeSkin = Path.GetFileName((p.skinPath ?? "").Replace('\\', '/')).Replace("|", "").Replace(";", "");
            sb.Append(p.index).Append('|')
              .Append(safeName).Append('|')
              .Append(p.isHost ? "1" : "0").Append('|')
              .Append(p.isReady ? "1" : "0").Append('|')
              .Append(p.teamId).Append('|')
              .Append(safeSkin).Append(';');
        }
        return sb.ToString();
    }

    private void ApplyLobbyRosterString(string rosterStr)
    {
        if (string.IsNullOrEmpty(rosterStr)) return;
        lobbyPlayers.Clear();
        HashSet<ushort> seenIdx = new HashSet<ushort>();
        string[] entries = rosterStr.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < entries.Length; i++)
        {
            string[] parts = entries[i].Split('|');
            if (parts.Length >= 6 && ushort.TryParse(parts[0], out ushort uIdx))
            {
                if (!seenIdx.Add(uIdx)) continue;
                int.TryParse(parts[4], out int tId);
                bool readyFlag = parts[3] == "1";
                if (uIdx == LocalUserIndex)
                {
                    isLocalReady = readyFlag;
                }
                lobbyPlayers.Add(new NetworkPlayerEntry
                {
                    index = uIdx,
                    name = parts[1],
                    isHost = parts[2] == "1",
                    isReady = readyFlag,
                    teamId = tId,
                    skinPath = parts[5]
                });
            }
        }
    }

    public int GetReadyPartyCount()
    {
        if (!InRoom || lobbyPlayers.Count == 0) return 1;
        int ready = 0;
        for (int i = 0; i < lobbyPlayers.Count; i++)
        {
            if (lobbyPlayers[i] != null && (lobbyPlayers[i].isHost || lobbyPlayers[i].isReady))
                ready++;
        }
        return ready;
    }

    public bool AreAllPartyMembersReady()
    {
        if (!InRoom || lobbyPlayers.Count <= 1) return true;
        for (int i = 0; i < lobbyPlayers.Count; i++)
        {
            if (lobbyPlayers[i] != null && !lobbyPlayers[i].isHost && !lobbyPlayers[i].isReady)
                return false;
        }
        return true;
    }

    public void KickPlayerFromParty(ushort targetUserIndex, string reason = null)
    {
        Dictionary<string, string> kickFields = string.IsNullOrEmpty(reason) ? null : new Dictionary<string, string> { ["s:reason"] = reason };
        if (!IsHost || targetUserIndex == 0) return;

        if (isRelayHost)
        {
            byte[] kickPkt = EncodeDirectIpPacket(0, targetUserIndex, "SYS_KICK_PLAYER", kickFields);
            NetworkConnection targetConn = default;
            foreach (var kv in relayClientMap)
            {
                if (kv.Value != null && kv.Value.userIndex == targetUserIndex)
                {
                    targetConn = kv.Key;
                    break;
                }
            }
            if (targetConn.IsCreated)
            {
                SendRelayPacketToConnection(targetConn, kickPkt);
                try { relayDriver.ScheduleFlushSend().Complete(); } catch {}
                try { relayDriver.Disconnect(targetConn); } catch {}
                relayConnections.Remove(targetConn);
                relayClientMap.Remove(targetConn);
            }
            lobbyPlayers.RemoveAll(p => p.index == targetUserIndex);
            EliminateFighterOfDepartedPlayer(targetUserIndex);
            BroadcastDirectIpLobbyRoster();
        }
        else if (isDirectIpHost)
        {
            byte[] kickPkt = EncodeDirectIpPacket(0, targetUserIndex, "SYS_KICK_PLAYER", kickFields);
            lock (directIpClientsLock)
            {
                var conn = directIpClients.Find(c => c.userIndex == targetUserIndex);
                if (conn != null)
                {
                    for (int b = 0; b < 3; b++)
                    {
                        SendDirectIpPacketToConnection(conn, kickPkt);
                    }
                    try { conn.client?.Close(); } catch {}
                    directIpClients.Remove(conn);
                }
            }
            lobbyPlayers.RemoveAll(p => p.index == targetUserIndex);
            EliminateFighterOfDepartedPlayer(targetUserIndex);
            BroadcastDirectIpLobbyRoster();
        }
    }

    private void BroadcastDirectIpLobbyRoster()
    {
        if (!isDirectIpHost && !isRelayHost) return;

        string rosterStr = BuildLobbyRosterString();

        Dictionary<string, string> fields = new Dictionary<string, string>
        {
            ["s:roster"] = rosterStr,
            ["s:roomName"] = currentRoomName,
            ["i:mode"] = ((int)roomPartyMode).ToString(),
            ["b:fillAi"] = roomFillAi ? "1" : "0",
            ["b:inMatch"] = isInMatch ? "1" : "0"
        };

        SendDirectIpRpcPacket("SYS_LOBBY_ROSTER", 0, (ushort)UserId.All, fields);
    }

    public void KickLocalClientBecauseHostLeft(string reason = "Host left the party — returned to lobby")
    {
        StopDirectIp();
        isLocalOfflineRoom = false;
        currentRoomName = "";
        currentInviteCode = "";
        isLocalReady = false;
        isInMatch = false;
        lobbyPlayers.Clear();
        status = NetworkStatus.Online;
        statusMessage = reason;

        if (MainMenu.Instance != null)
        {
            MainMenu.Instance.CleanupPartyMemberPreviews();
        }

        if (PigGame.Instance != null || (MainMenu.Instance != null && MainMenu.Instance.currentState == MainMenu.MenuState.InGame))
        {
            MainMenu.ReturnToMenu();
        }
    }

    private static bool IsHostOnlyMessage(string procName)
    {
        if (string.IsNullOrEmpty(procName)) return true;
        if (procName.StartsWith("SYS_", StringComparison.Ordinal))
        {
            // Clients legitimately send these to the Host
            return procName != "SYS_CONNECT" && procName != "SYS_PING" && procName != "SYS_PONG" && procName != "SYS_CLIENT_LEFT";
        }
        return procName == "PR_StartMatch" || procName == "PR_MatchEnded" || procName == "PR_ReturnToLobby" ||
               procName == "PR_InventoryReply" || procName == "PR_InventoryWorld" || procName == "PR_ChestOpened" ||
               procName == "PR_AiBatchSync" || procName == "PR_PosBatch" || procName == "PR_PatchInfo" || procName == "PR_PatchChunk";
    }

    /// <summary>Host relays a client's packet to other clients only if it is ordinary gameplay traffic.</summary>
    private static bool ShouldRelayClientPacket(string procName)
    {
        return !string.IsNullOrEmpty(procName) && !procName.StartsWith("SYS_", StringComparison.Ordinal) && !IsHostOnlyMessage(procName);
    }

    private void ProcessMainThreadDirectPackets()
    {
        while (mainThreadActions.TryDequeue(out Action act))
        {
            try { act?.Invoke(); } catch (Exception ex) { Debug.LogWarning("[PigRoyale] MainThreadAction: " + ex.Message); }
        }

        while (mainThreadPacketQueue.TryDequeue(out QueuedDirectPacket pkt))
        {
            try
            {
                if (pkt.fields == null) pkt.fields = new Dictionary<string, string>(StringComparer.Ordinal);

                // Control messages and Host-only RPCs are only trusted when they come from the Host (user index 0)
                if (pkt.fromUser != 0 && IsHostOnlyMessage(pkt.procName))
                {
                    continue;
                }

                if (pkt.procName == "SYS_HOST_LEFT")
                {
                    if (!IsHost)
                    {
                        KickLocalClientBecauseHostLeft("Host left the party — everyone was kicked to main menu");
                    }
                    continue;
                }

                if (pkt.procName == "SYS_KICK_PLAYER")
                {
                    if (!IsHost)
                    {
                        string kickReason = pkt.fields != null && pkt.fields.TryGetValue("s:reason", out string kr) ? kr : "";
                        if (kickReason.StartsWith(PigVersion.RejectPrefix))
                        {
                            int.TryParse(kickReason.Substring(PigVersion.RejectPrefix.Length), out int hostProto);
                            KickLocalClientBecauseHostLeft(PigVersion.MismatchMessage(hostProto));
                        }
                        else KickLocalClientBecauseHostLeft("You were kicked from the party by the Host");
                    }
                    continue;
                }

                if (pkt.procName == "SYS_WELCOME")
                {
                    int welcomeProto = PigVersion.Parse(pkt.fields);
                    if (!IsHost && welcomeProto != PigVersion.NetProtocol)
                    {
                        KickLocalClientBecauseHostLeft(PigVersion.MismatchMessage(welcomeProto));
                        continue;
                    }
                    bool wasAlreadyConnected = isRelayClient ? !isRelayConnecting : isDirectIpClient;
                    if (pkt.fields.TryGetValue("i:assignedIndex", out string idxStr) && ushort.TryParse(idxStr, out ushort myIdx))
                    {
                        localDirectIpIndex = myIdx;
                    }
                    if (pkt.fields.TryGetValue("s:roomName", out string rName)) currentRoomName = rName;
                    if (pkt.fields.TryGetValue("i:mode", out string mStr) && int.TryParse(mStr, out int mVal)) roomPartyMode = (BattlePartyMode)mVal;
                    if (pkt.fields.TryGetValue("b:fillAi", out string fStr)) roomFillAi = (fStr == "1");

                    if (isRelayClient || isRelayConnecting)
                    {
                        isRelayClient = true;
                        isRelayHost = false;
                        isRelayConnecting = false;
                    }
                    else
                    {
                        isDirectIpClient = true;
                        isDirectIpHost = false;
                        isDirectIpConnecting = false;
                    }
                    isLocalOfflineRoom = false;
                    if (!wasAlreadyConnected)
                    {
                        isLocalReady = false;
                    }
                    Interlocked.Exchange(ref lastHostPacketTicks, DateTime.UtcNow.Ticks);
                    status = NetworkStatus.Online;
                    statusMessage = isRelayClient
                        ? $"CONNECTED VIA RELAY (CODE: {relayJoinCode}) • Player #{localDirectIpIndex}"
                        : $"CONNECTED TO HOST ({connectedHostIp}:{activeDirectIpPort}) • Player #{localDirectIpIndex}";

                    if (!wasAlreadyConnected)
                    {
                        Debug.Log($"[PigRoyale] Connected to Host! Assigned UserIndex={localDirectIpIndex}");
                        BroadcastLocalSkin();
                    }
                    continue;
                }

                if (pkt.procName == "SYS_LOBBY_ROSTER")
                {
                    if (pkt.fields.TryGetValue("s:roomName", out string rName)) currentRoomName = rName;
                    if (pkt.fields.TryGetValue("i:mode", out string mStr) && int.TryParse(mStr, out int mVal)) roomPartyMode = (BattlePartyMode)mVal;
                    if (pkt.fields.TryGetValue("b:fillAi", out string fStr)) roomFillAi = (fStr == "1");

                    if (pkt.fields.TryGetValue("s:roster", out string rosterStr))
                    {
                        ApplyLobbyRosterString(rosterStr);
                    }

                    // CRITICAL FIX (#5): If the Host returned to the lobby (b:inMatch == "0") while a Client is still in the match,
                    // immediately bring the Client back to the lobby so they are never stranded with frozen pigs!
                    if (!IsHost && pkt.fields.TryGetValue("b:inMatch", out string inMatchStr) && inMatchStr == "0")
                    {
                        if ((isInMatch || PigGame.Instance != null || (MainMenu.Instance != null && MainMenu.Instance.currentState == MainMenu.MenuState.InGame)) &&
                            (Time.realtimeSinceStartup - lastMatchStartTime > 1.5f))
                        {
                            isInMatch = false;
                            lastLaunchedMatchSeed = -1;
                            statusMessage = "Host returned to lobby — brought party back to lobby";
                            MainMenu.ReturnToMenu();
                        }
                    }
                    continue;
                }

                if (pkt.procName == "SYS_CLIENT_START_MATCH" || pkt.procName == "SYS_CLIENT_SETTINGS")
                {
                    // Host-only enforcement: non-host clients cannot start matches or override lobby settings
                    continue;
                }

                if (registeredRpcs.TryGetValue(pkt.procName, out RemoteProcedure callback) && callback != null)
                {
                    // A non-Host sender can only speak for its own fighter: pin identity fields to the transport-verified sender
                    if (pkt.fromUser != 0)
                    {
                        string senderStr = pkt.fromUser.ToString();
                        if (pkt.fields.ContainsKey("i:user")) pkt.fields["i:user"] = senderStr;
                        if (pkt.fields.ContainsKey("i:u")) pkt.fields["i:u"] = senderStr;
                        if (pkt.fields.ContainsKey("i:a")) pkt.fields["i:a"] = senderStr;
                    }
                    ProcedureParameters p = BuildProcedureParameters(pkt.fields);
                    callback.Invoke(pkt.fromUser, p, 0, null);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PigRoyale] DirectPacket ({pkt.procName}) warning: " + ex.Message);
            }
        }
    }

    #endregion

    public static void InitializeAlterunaAppId(object mgr = null)
    {
        Application.runInBackground = true;
    }

    public void EnsureMultiplayerManager()
    {
        RegisterCoreRpcs();
    }

    public void SetPlayerNickname(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        localPlayerName = newName.Trim();
        PlayerPrefs.SetString("PigRoyale_Nick", localPlayerName);
        PlayerPrefs.Save();

        NetworkPlayerEntry myEntry = lobbyPlayers.Find(p => p.index == LocalUserIndex);
        if (myEntry != null)
        {
            myEntry.name = localPlayerName;
        }

        if (InRoom)
        {
            BroadcastLocalSkin();
        }
    }

    #region Room Management

    public void ConnectCloud()
    {
        RefreshLocalIpAddresses();
    }

    public void RefreshRoomList()
    {
        RefreshLocalIpAddresses();
    }

    public void QuickMatch()
    {
        var lanSrv = PigLanDiscovery.GetFirstActiveServer();
        if (lanSrv != null)
        {
            ConnectByIp($"{lanSrv.ipAddress}:{lanSrv.port}");
            return;
        }
        if (!string.IsNullOrWhiteSpace(lastJoinIpInput))
        {
            ConnectByIp(lastJoinIpInput);
        }
    }

    public void CreateRoom(string roomName, BattlePartyMode mode, bool fillAi, int maxPlayers = PigGame.MAX_MATCH_PLAYERS)
    {
        HostByIp(roomName, mode, fillAi, DEFAULT_DIRECT_IP_PORT);
    }

    public void JoinRoom(Room room)
    {
        if (room == null) return;
    }

    public bool JoinRoomByName(string targetName)
    {
        if (string.IsNullOrWhiteSpace(targetName))
        {
            return false;
        }
        return ConnectByIp(targetName.Trim());
    }

    public static bool LooksLikeIpAddress(string input)
    {
        return !string.IsNullOrWhiteSpace(input);
    }

    public void LeaveRoom()
    {
        StopDirectIp();
        isLocalOfflineRoom = false;
        currentRoomName = "";
        currentInviteCode = "";
        isLocalReady = false;
        isInMatch = false;
        lobbyPlayers.Clear();
        if (MainMenu.Instance != null)
        {
            MainMenu.Instance.CleanupPartyMemberPreviews();
        }
        RefreshRoomList();
    }

    /// <summary>Match ended: clear everyone's ready flag locally so the party readies up again for a rematch.</summary>
    public void ResetReadyForRematch()
    {
        isLocalReady = false;
        for (int i = 0; i < lobbyPlayers.Count; i++)
            if (lobbyPlayers[i] != null && !lobbyPlayers[i].isHost) lobbyPlayers[i].isReady = false;
    }

    public void ToggleReady()
    {
        if (!InRoom) return;
        isLocalReady = !isLocalReady;

        NetworkPlayerEntry me = lobbyPlayers.Find(p => p.index == LocalUserIndex);
        if (me != null) me.isReady = isLocalReady;

        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)LocalUserIndex);
        p.Set("ready", isLocalReady);
        InvokeRpc("PR_MarkReady", (ushort)UserId.All, p);

        if (isDirectIpHost || isRelayHost)
        {
            BroadcastDirectIpLobbyRoster();
        }
    }

    public void ToggleFillAiInLobby()
    {
        if (!IsHost) return;
        roomFillAi = !roomFillAi;
        if (isDirectIpHost || isRelayHost)
        {
            BroadcastDirectIpLobbyRoster();
        }
    }

    public void SetPartyModeInLobby(BattlePartyMode newMode)
    {
        if (!IsHost) return;
        roomPartyMode = newMode;
        if (isDirectIpHost || isRelayHost)
        {
            BroadcastDirectIpLobbyRoster();
        }
    }

    public void StartMatch()
    {
        // Strictly only the Host can start the match!
        if (!IsHost) return;

        // Require all non-host party members to be Ready before starting!
        if (!AreAllPartyMembersReady())
        {
            statusMessage = $"Waiting for all party members to Ready Up ({GetReadyPartyCount()}/{lobbyPlayers.Count})!";
            return;
        }

        lastMatchStartTime = Time.realtimeSinceStartup;
        System.Random matchRng = new System.Random(Guid.NewGuid().GetHashCode());
        float busAngle = (float)(matchRng.NextDouble() * Math.PI * 2.0);
        int seed = matchRng.Next(1000, 999999);

        RebuildLobbyPlayersList();
        string rosterStr = BuildLobbyRosterString();

        ProcedureParameters p = new ProcedureParameters();
        p.Set("seed", seed);
        p.Set("busAngle", busAngle);
        p.Set("mode", (int)roomPartyMode);
        p.Set("fillAi", roomFillAi);
        p.Set("roster", rosterStr);

        InvokeRpc("PR_StartMatch", (ushort)UserId.All, p);
        if (isDirectIpHost || isRelayHost)
        {
            StartCoroutine(RepeatMatchStartBurstCoroutine(seed, busAngle, roomPartyMode, roomFillAi, rosterStr));
        }

        LaunchMatchInternal(seed, busAngle, roomPartyMode, roomFillAi);
    }

    private IEnumerator RepeatMatchStartBurstCoroutine(int seed, float busAngle, BattlePartyMode mode, bool fillAi, string rosterStr)
    {
        for (int i = 0; i < 3; i++)
        {
            yield return new WaitForSecondsRealtime(0.12f);
            if (!isDirectIpHost && !isRelayHost) yield break;
            ProcedureParameters p = new ProcedureParameters();
            p.Set("seed", seed);
            p.Set("busAngle", busAngle);
            p.Set("mode", (int)mode);
            p.Set("fillAi", fillAi);
            p.Set("roster", rosterStr ?? "");
            InvokeRpc("PR_StartMatch", (ushort)UserId.All, p);
        }
    }

    private void RebuildLobbyPlayersList()
    {
        string mySkinPath = GetLocalEquippedSkinFileName();

        if (isDirectIpHost || isRelayHost)
        {
            // Remove any duplicate index 0 entries
            int firstHostIdx = -1;
            for (int i = lobbyPlayers.Count - 1; i >= 0; i--)
            {
                if (lobbyPlayers[i].index == 0)
                {
                    if (firstHostIdx == -1) firstHostIdx = i;
                    else lobbyPlayers.RemoveAt(i);
                }
            }

            NetworkPlayerEntry hostEntry = lobbyPlayers.Find(p => p.index == 0);
            if (hostEntry == null)
            {
                lobbyPlayers.Insert(0, new NetworkPlayerEntry
                {
                    index = 0,
                    name = localPlayerName,
                    isHost = true,
                    isReady = true,
                    teamId = (roomPartyMode == BattlePartyMode.Solo) ? 100 : 0,
                    skinPath = mySkinPath
                });
            }
            else
            {
                hostEntry.name = localPlayerName;
                hostEntry.isHost = true;
                hostEntry.isReady = true;
                hostEntry.skinPath = mySkinPath;
            }
            BroadcastDirectIpLobbyRoster();
            return;
        }
    }

    public void BroadcastLocalSkin()
    {
        string equippedPath = GetLocalEquippedSkinFileName();
        if (!InRoom) return;

        NetworkPlayerEntry me = lobbyPlayers.Find(p => p.index == LocalUserIndex);
        if (me != null)
        {
            me.skinPath = equippedPath;
            me.name = localPlayerName;
        }

        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)LocalUserIndex);
        p.Set("name", localPlayerName);
        p.Set("skin", equippedPath ?? "");
        InvokeRpc("PR_PlayerSkin", (ushort)UserId.All, p);

        if (isDirectIpHost || isRelayHost)
        {
            BroadcastDirectIpLobbyRoster();
        }
    }

    #endregion

    #region Remote Procedures (RPCs)

    private void OnRpcStartMatch(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        // Only accept match start RPC from the Host (index 0)
        if (IsDirectIpActive && fromUser != 0) return;

        int seed = 12345;
        float busAngle = 0f;
        int modeVal = 0;
        bool fillAi = true;
        string rosterStr = "";

        p.Get("seed", out seed);
        p.Get("busAngle", out busAngle);
        p.Get("mode", out modeVal);
        p.Get("fillAi", out fillAi);
        p.Get("roster", out rosterStr);

        if (!string.IsNullOrEmpty(rosterStr))
        {
            ApplyLobbyRosterString(rosterStr);
        }
        roomPartyMode = (BattlePartyMode)modeVal;
        roomFillAi = fillAi;

        if (isInMatch && seed == lastLaunchedMatchSeed && PigGame.Instance != null)
        {
            return;
        }

        LaunchMatchInternal(seed, busAngle, (BattlePartyMode)modeVal, fillAi);
    }

    private void LaunchMatchInternal(int seed, float busAngle, BattlePartyMode mode, bool fillAi)
    {
        lastLaunchedMatchSeed = seed;
        lastMatchStartTime = Time.realtimeSinceStartup;
        isInMatch = true;
        PigParryNet.ResetMatch();

        // CRITICAL FIX (#13): If a previous match or death/elimination screen is still open when the Host starts a new game,
        // completely clean up the old PigGame instance and any leftover Battle Bus / fighters first!
        if (PigGame.Instance != null)
        {
            PigGame.Instance.CleanupGameImmediate();
        }

        if (MainMenu.Instance != null)
        {
            MainMenu.Instance.currentState = MainMenu.MenuState.InGame;
            MainMenu.Instance.CleanupMenuPreviewPig();
        }

        string mySkinPath = "";
        if (MainMenu.Instance != null && MainMenu.Instance.skins != null &&
            MainMenu.Instance.equippedSkinIndex >= 0 && MainMenu.Instance.equippedSkinIndex < MainMenu.Instance.skins.Count)
        {
            mySkinPath = MainMenu.Instance.skins[MainMenu.Instance.equippedSkinIndex].filePath;
        }

        PigGame.StartMultiplayerGame(mySkinPath, mode, fillAi, busAngle, seed, lobbyPlayers);
    }

    private void OnRpcMarkReady(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        int user = 0;
        bool ready = false;
        p.Get("user", out user);
        p.Get("ready", out ready);

        NetworkPlayerEntry entry = lobbyPlayers.Find(e => e.index == (ushort)user);
        if (entry != null)
        {
            entry.isReady = ready;
        }

        if (isDirectIpHost || isRelayHost)
        {
            BroadcastDirectIpLobbyRoster();
        }
    }

    private void OnRpcPlayerSkin(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        int user = 0;
        string pName = "";
        string skin = "";
        p.Get("user", out user);
        p.Get("name", out pName);
        p.Get("skin", out skin);

        if (!string.IsNullOrEmpty(skin))
        {
            skin = Path.GetFileName(skin.Replace('\\', '/'));
        }

        ushort uIdx = (ushort)user;
        if ((isDirectIpHost || isRelayHost) && !string.IsNullOrEmpty(pName))
        {
            lobbyPlayers.RemoveAll(e => !e.isHost && e.index != uIdx && string.Equals(e.name, pName, StringComparison.OrdinalIgnoreCase) && !IsUserIndexConnected(e.index));
        }

        NetworkPlayerEntry entry = lobbyPlayers.Find(e => e.index == uIdx);
        if (entry == null && (isDirectIpHost || isRelayHost) && uIdx != 0)
        {
            int slotIdx = lobbyPlayers.Count;
            entry = new NetworkPlayerEntry
            {
                index = uIdx,
                name = !string.IsNullOrEmpty(pName) ? pName : $"PigPlayer_{uIdx}",
                isHost = false,
                isReady = false,
                teamId = (roomPartyMode == BattlePartyMode.Solo) ? (100 + uIdx) : ((roomPartyMode == BattlePartyMode.Duo) ? (slotIdx / 2) : (slotIdx / 4)),
                skinPath = skin
            };
            lobbyPlayers.Add(entry);
        }
        else if (entry != null)
        {
            if (!string.IsNullOrEmpty(pName)) entry.name = pName;
            if (!string.IsNullOrEmpty(skin)) entry.skinPath = skin;
        }

        if (isDirectIpHost || isRelayHost)
        {
            BroadcastDirectIpLobbyRoster();
        }
    }

    private void OnRpcPosSync(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (!isInMatch || PigGame.Instance == null) return;

        int user = 0;
        float px = 0f, py = 0f, pz = 0f;
        float ry = 0f;
        float rx = 16f;
        bool skydiving = false;
        bool tackling = false;
        bool ramming = false;
        float health = 100f;

        p.Get("u", out user);
        p.Get("px", out px);
        p.Get("py", out py);
        p.Get("pz", out pz);
        p.Get("ry", out ry);
        if (!p.Get("rx", out rx)) rx = 16f;
        p.Get("sky", out skydiving);
        p.Get("ff", out bool freefall); // Missing on older peers: skydiving meant gliding.
        p.Get("tac", out tackling);
        p.Get("ram", out ramming);
        p.Get("hp", out health);
        bool downed = false;
        bool hasDowned = p.Get("down", out downed);
        p.Get("ride", out bool riding);
        p.Get("spr", out bool sprinting);
        p.Get("sld", out bool sliding);
        p.Get("blk", out bool blocking);
        p.Get("gbk", out bool guardBroken);
        float aimPitch = p.Get("ap", out float apValue) ? apValue : float.NaN;   // older peers: none
        float aimYaw = p.Get("ay", out float ayValue) ? ayValue : ry;
        float downedHp = -1f;
        if (!p.Get("dhp", out downedHp)) downedHp = -1f;

        p.Get("isp", out float shield);
        p.Get("ibb", out float bubble);
        p.Get("isq", out int shieldSequence);

        // Host keeps the latest state of every human so it can send batched updates to clients that support them
        if (IsHost) RecordHostPosState((ushort)user, new Vector3(px, py, pz), ry, rx, health, downedHp,
            PackPosFlags(skydiving, tackling, ramming, downed, riding, freefall, sprinting, sliding, blocking, guardBroken), shield, bubble, shieldSequence, aimPitch);

        ApplyRemoteHumanState(user, px, py, pz, ry, rx, skydiving, tackling, ramming, health, hasDowned, downed, riding, downedHp, freefall, shield, bubble, shieldSequence, sprinting, sliding,
            blocking, guardBroken, aimPitch, aimYaw);
    }

    private void ApplyRemoteHumanState(int user, float px, float py, float pz, float ry, float rx, bool skydiving, bool tackling,
        bool ramming, float health, bool hasDowned, bool downed, bool riding, float downedHp, bool freefall,
        float shield = 0f, float bubble = 0f, int shieldSequence = 0, bool sprinting = false, bool sliding = false,
        bool blocking = false, bool guardBroken = false, float aimPitch = float.NaN, float aimYaw = float.NaN)
    {
        ushort uIndex = (ushort)user;
        PigFighter fighter = PigGame.Instance.GetFighterByNetworkUserIndex(uIndex);
        if (fighter != null && fighter.isNetworkRemote)
        {
            if (fighter.isBattleBusPassenger)
            {
                if (BattleBusController.Instance != null)
                {
                    var pass = BattleBusController.Instance.passengers.Find(bp => bp.fighter == fighter);
                    if (pass != null) pass.hasJumped = true;
                }
                fighter.isBattleBusPassenger = false;
                fighter.transform.SetParent(null, true);
                if (fighter.modelVisual != null)
                    fighter.modelVisual.gameObject.SetActive(true);
                if (fighter.characterController != null)
                    fighter.characterController.enabled = true;
            }
            else if (fighter.modelVisual != null && !fighter.modelVisual.gameObject.activeSelf && !fighter.isEliminated)
            {
                fighter.modelVisual.gameObject.SetActive(true);
            }

            fighter.netTargetPos = new Vector3(px, py, pz);
            fighter.netTargetRot = Quaternion.Euler(0f, ry, 0f);
            fighter.netTargetPitch = Mathf.Clamp(rx, RobloxCameraController.MinimumLookPitch, RobloxCameraController.MaximumLookPitch);
            fighter.ApplyDropStateFromNetwork(skydiving, !freefall);
            fighter.currentHP = health;
            if (hasDowned) fighter.SetDownedFromNetwork(downed, downedHp);
            fighter.ApplyInventoryShield(shieldSequence, shield, bubble);
            fighter.isRidingVehicle = riding;
            fighter.ApplyMoveAnimStateFromNetwork(sprinting, sliding);
            fighter.ApplyBlockStateFromNetwork(blocking, guardBroken);
            fighter.ApplyAimFromNetwork(aimPitch, float.IsNaN(aimYaw) ? ry : aimYaw);

            if (tackling && !fighter.isTackling)
            {
                fighter.StartTackle();
            }
        }
    }

    // ======================== BATCHED POSITION RELAY (big human lobbies) ========================
    // With many humans the host would forward every client's PR_PosSync to every other client (N^2 packets).
    // Instead, clients that announce "posbatch" support get one PR_PosBatch per tick with everyone's latest state,
    // where far-away pigs are refreshed less often. Older clients and small parties keep the raw stream.

    private static int PackPosFlags(bool sky, bool tac, bool ram, bool down, bool ride, bool freefall, bool sprint = false, bool slide = false,
        bool block = false, bool guardBroken = false)
    {
        return (sky ? 1 : 0) | (tac ? 2 : 0) | (ram ? 4 : 0) | (down ? 8 : 0) | (ride ? 16 : 0) | (sky && freefall ? 32 : 0) // Freefall bit: old sky-only packets still glide.
            | (sprint ? 64 : 0) | (slide ? 128 : 0)    // Procedural sprint / slide animations on remote pigs
            | (block ? 256 : 0) | (guardBroken ? 512 : 0);   // Block pose + shield arc, guard-broken burst
    }

    private void RecordHostPosState(ushort user, Vector3 pos, float ry, float rx, float hp, float dhp, int flags, float shield, float bubble, int shieldSequence,
        float ap = float.NaN)
    {
        if (!hostPosStates.TryGetValue(user, out HostPosState st))
        {
            st = new HostPosState();
            hostPosStates[user] = st;
        }
        st.pos = pos;
        st.ry = ry;
        st.rx = rx;
        st.hp = hp;
        st.dhp = dhp;
        st.shield = shield; st.bubble = bubble; st.shieldSequence = shieldSequence;
        st.flags = flags;
        st.ap = ap;
        st.seq++;
    }

    private void UpdatePosBatchRelayState()
    {
        bool active = IsHost && isInMatch && (forceBatchedPosRelay || lobbyPlayers.Count >= POS_BATCH_MIN_HUMANS);
        posBatchRelayActive = active;
        if (!isInMatch && (hostPosStates.Count > 0 || hostPosPairSent.Count > 0))
        {
            hostPosStates.Clear();
            hostPosPairSent.Clear();
        }
    }

    private void SendHostPosBatches()
    {
        UpdatePosBatchRelayState();
        if (!posBatchRelayActive || hostPosStates.Count == 0) return;
        posBatchTick++;

        // Everyone who should get batches instead of the raw stream
        posBatchReceivers.Clear();
        foreach (var kv in relayClientMap)
        {
            if (kv.Value != null && kv.Value.posBatchCapable && kv.Value.connection.IsCreated) posBatchReceivers.Add(kv.Value.userIndex);
        }
        lock (directIpClientsLock)
        {
            for (int i = 0; i < directIpClients.Count; i++)
            {
                if (directIpClients[i].posBatchCapable) posBatchReceivers.Add(directIpClients[i].userIndex);
            }
        }
        if (posBatchReceivers.Count == 0) return;

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        StringBuilder sb = new StringBuilder(POS_BATCH_MAX_CHARS + 64);

        for (int r = 0; r < posBatchReceivers.Count; r++)
        {
            ushort receiver = posBatchReceivers[r];
            Vector3 receiverPos = hostPosStates.TryGetValue(receiver, out HostPosState rs) ? rs.pos : Vector3.zero;
            bool receiverKnown = rs != null;
            sb.Length = 0;

            foreach (var kv in hostPosStates)
            {
                ushort subject = kv.Key;
                if (subject == receiver) continue;
                HostPosState st = kv.Value;
                uint pairKey = ((uint)receiver << 16) | subject;
                hostPosPairSent.TryGetValue(pairKey, out PosPairSent sent);
                if (sent.seq == st.seq) continue; // nothing new

                // Distance tiers: close pigs every tick, mid every 2nd tick, far every 4th (state changes go out at once)
                float dist = receiverKnown ? Vector3.Distance(receiverPos, st.pos) : 0f;
                int interval = dist <= 85f ? 1 : (dist <= 200f ? 2 : 4);
                bool changed = sent.flags != st.flags || Mathf.Abs(sent.hp - st.hp) >= 1f;
                if (!changed && posBatchTick - sent.tick < interval) continue;

                string entry = subject.ToString(inv) + "|" +
                    st.pos.x.ToString("F2", inv) + "|" + st.pos.y.ToString("F2", inv) + "|" + st.pos.z.ToString("F2", inv) + "|" +
                    st.ry.ToString("F1", inv) + "|" + st.rx.ToString("F0", inv) + "|" +
                    (Mathf.Ceil(st.hp * 10f) / 10f).ToString("F1", inv) + "|" + st.flags.ToString(inv) + "|" +
                    ((st.flags & 8) != 0 ? (Mathf.Ceil(st.dhp * 10f) / 10f).ToString("F1", inv) : "") + "|" +
                    st.shield.ToString("F2", inv) + "|" + st.bubble.ToString("F2", inv) + "|" + st.shieldSequence.ToString(inv) + "|" +
                    (float.IsNaN(st.ap) ? "" : st.ap.ToString("F0", inv)) + ";";   // [12] aim pitch (older peers ignore)

                if (sb.Length > 0 && sb.Length + entry.Length > POS_BATCH_MAX_CHARS)
                {
                    SendPosBatchTo(receiver, sb.ToString());
                    sb.Length = 0;
                }
                sb.Append(entry);
                hostPosPairSent[pairKey] = new PosPairSent { seq = st.seq, flags = st.flags, hp = st.hp, tick = posBatchTick };
            }

            if (sb.Length > 0) SendPosBatchTo(receiver, sb.ToString());
        }
    }

    private void SendPosBatchTo(ushort receiver, string batch)
    {
        ProcedureParameters p = new ProcedureParameters();
        p.Set("posBatch", batch);
        InvokeRpc("PR_PosBatch", receiver, p);
    }

    private void OnRpcPosBatch(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (!isInMatch || IsHost || PigGame.Instance == null) return;
        if (!p.Get("posBatch", out string batch) || string.IsNullOrEmpty(batch)) return;

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var style = System.Globalization.NumberStyles.Float;
        string[] entries = batch.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < entries.Length; i++)
        {
            string[] f = entries[i].Split('|');
            if (f.Length < 9) continue;
            if (!int.TryParse(f[0], out int user)) continue;
            float.TryParse(f[1], style, inv, out float px);
            float.TryParse(f[2], style, inv, out float py);
            float.TryParse(f[3], style, inv, out float pz);
            float.TryParse(f[4], style, inv, out float ry);
            float.TryParse(f[5], style, inv, out float rx);
            float.TryParse(f[6], style, inv, out float hp);
            int.TryParse(f[7], out int flags);
            float dhp = -1f;
            if (f[8].Length > 0) float.TryParse(f[8], style, inv, out dhp);

            float shield = 0f, bubble = 0f;
            int shieldSequence = 0;
            if (f.Length >= 12)
            {
                float.TryParse(f[9], style, inv, out shield);
                float.TryParse(f[10], style, inv, out bubble);
                int.TryParse(f[11], out shieldSequence);
            }
            float aimPitch = float.NaN;
            if (f.Length >= 13 && f[12].Length > 0) float.TryParse(f[12], style, inv, out aimPitch);
            bool down = (flags & 8) != 0;
            ApplyRemoteHumanState(user, px, py, pz, ry, rx, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, hp,
                true, down, (flags & 16) != 0, down ? dhp : -1f, (flags & 32) != 0, shield, bubble, shieldSequence,
                (flags & 64) != 0, (flags & 128) != 0, (flags & 256) != 0, (flags & 512) != 0, aimPitch, ry);
        }
    }

    private void OnRpcAiBatchSync(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (!isInMatch || IsHost || PigGame.Instance == null) return;

        string batch = "";
        p.Get("aiBatch", out batch);
        if (string.IsNullOrEmpty(batch)) return;

        string[] entries = batch.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < entries.Length; i++)
        {
            string[] parts = entries[i].Split('|');
            if (parts.Length < 9) continue;

            if (!ushort.TryParse(parts[0], out ushort uIndex)) continue;
            PigFighter fighter = PigGame.Instance.GetFighterByNetworkUserIndex(uIndex);
            if (fighter == null || !fighter.isNetworkRemote) continue;

            bool elim = parts[8] == "1";
            if (elim)
            {
                if (!fighter.isEliminated)
                {
                    fighter.EliminatePig(fromNetwork: true);
                }
                continue;
            }

            bool onBus = parts.Length >= 10 && parts[9] == "1";
            if (onBus) continue;

            if (parts.Length >= 16 && int.TryParse(parts[15], out int blockFlags))
                fighter.ApplyBlockStateFromNetwork((blockFlags & 1) != 0, (blockFlags & 2) != 0);

            if (parts.Length >= 11) fighter.SetDownedFromNetwork(parts[10] == "1", -1f);

            float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float px);
            float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float py);
            float.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pz);
            float.TryParse(parts[4], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ry);
            bool skydiving = parts[5] == "1";
            bool freefall = parts.Length >= 12 && parts[11] == "1";
            bool tackling = parts[6] == "1";
            float.TryParse(parts[7], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float hp);

            if (fighter.isBattleBusPassenger)
            {
                if (BattleBusController.Instance != null)
                {
                    var pass = BattleBusController.Instance.passengers.Find(bp => bp.fighter == fighter);
                    if (pass != null) pass.hasJumped = true;
                }
                fighter.isBattleBusPassenger = false;
                fighter.transform.SetParent(null, true);
                fighter.transform.position = new Vector3(px, py, pz);
                if (fighter.modelVisual != null)
                    fighter.modelVisual.gameObject.SetActive(true);
                if (fighter.characterController != null)
                    fighter.characterController.enabled = true;
            }
            else if (fighter.modelVisual != null && !fighter.modelVisual.gameObject.activeSelf && !fighter.isEliminated)
            {
                fighter.modelVisual.gameObject.SetActive(true);
            }

            fighter.netTargetPos = new Vector3(px, py, pz);
            fighter.netTargetRot = Quaternion.Euler(0f, ry, 0f);
            fighter.ApplyDropStateFromNetwork(skydiving, !freefall);
            fighter.currentHP = hp;
            if (parts.Length >= 15)
            {
                float.TryParse(parts[12], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float shield);
                float.TryParse(parts[13], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float bubble);
                int.TryParse(parts[14], out int shieldSequence);
                fighter.ApplyInventoryShield(shieldSequence, shield, bubble);
            }

            if (tackling && !fighter.isTackling)
            {
                fighter.StartTackle();
            }
        }
    }

    private void OnRpcMatchEnded(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        int winTeam = -1;
        string winnerName = "Champion";
        p.Get("winTeam", out winTeam);
        p.Get("winner", out winnerName);

        PigGame.Instance.ApplyNetworkMatchEnd(winTeam, winnerName);
    }

    private void OnRpcReturnToLobby(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        isInMatch = false;
        lastLaunchedMatchSeed = -1;
        statusMessage = "Host returned to lobby — brought party back to lobby";
        if (PigGame.Instance != null || (MainMenu.Instance != null && MainMenu.Instance.currentState == MainMenu.MenuState.InGame))
        {
            MainMenu.ReturnToMenu();
        }
    }

    private void OnRpcBusJump(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (BattleBusController.Instance == null) return;

        int user = 0;
        p.Get("user", out user);

        BattleBusController.BusPassenger passenger = BattleBusController.Instance.passengers.Find(
            pass => pass.fighter != null && pass.fighter.networkUserIndex == (ushort)user);

        if (passenger != null && !passenger.hasJumped)
        {
            BattleBusController.Instance.EjectPassenger(passenger, false);
        }
    }

    private void OnRpcChestOpened(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (BlitzIslandGenerator.Instance == null) return;

        int chestIndex = -1;
        p.Get("idx", out chestIndex);
        if (chestIndex < 0) return;

        BlitzIslandGenerator.Instance.MarkChestOpenedFromNetwork(chestIndex);
    }

    private void OnRpcPing(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null || !isInMatch) return;
        p.Get("user", out int user);
        int type = p.Get("t", out int t) ? t : -1;
        p.Get("idx", out int pingId);
        int targetId = p.Get("a", out int a) ? a : -1;
        p.Get("px", out float px);
        p.Get("py", out float py);
        p.Get("pz", out float pz);
        PigPingSystem pings = PigPingSystem.Ensure();
        if (pings != null) pings.ReceiveNetworkPing((ushort)user, type, pingId, targetId, new Vector3(px, py, pz));
    }

    // Ultimate target placement (e.g. Agent 67 Satellite Strike drop point). The ult activation itself (sound, marks)
    // travels through PR_Ability 200+type like every other power; this message only carries WHERE it lands.
    private void OnRpcUltStrike(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        p.Get("user", out int user);
        p.Get("px", out float px);
        p.Get("py", out float py);
        p.Get("pz", out float pz);
        p.Get("ry", out float yaw);
        int targetUser = p.Get("t", out int t) ? t : -1;
        PigFighter caster = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)user);
        if (caster == null || !caster.isNetworkRemote) return;
        // Each pig's ult decides what the point/direction/target mean (visual-only replica; caster's machine owns damage)
        caster.ApplyUltimateTargetFromNetwork(new Vector3(px, py, pz), yaw, targetUser);
    }

    /// <summary>Replicates where/at whom an ult was aimed. Shared by every pig's [Z].</summary>
    public void SendUltimateStrike(ushort userIndex, Vector3 point, float yaw = 0f, int targetUser = -1)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)userIndex);
        p.Set("px", point.x);
        p.Set("py", point.y);
        p.Set("pz", point.z);
        p.Set("ry", yaw);
        if (targetUser >= 0) p.Set("t", targetUser);
        InvokeRpc("PR_UltStrike", (ushort)UserId.All, p);
    }

    // ======================== DOWNED / REVIVE (Duos & Squads) ========================

    private void OnRpcDowned(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        p.Get("v", out int victim);
        p.Get("att", out string attackerName);
        if (!IsAuthorityForFighter(fromUser, (ushort)victim)) return;
        PigFighter f = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)victim);
        if (f == null || !f.isNetworkRemote) return;
        if (!string.IsNullOrEmpty(attackerName)) f.lastAttackerName = attackerName;
        if (p.Get("dc", out int downCause)) f.lastDamageCause = (PigKillCause)downCause;
        f.SetDownedFromNetwork(true, -1f);
    }

    private void OnRpcRevive(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        p.Get("v", out int victim);
        PigFighter f = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)victim);
        if (f != null && f.isDowned) f.Revive(fromNetwork: true);
    }

    public void SendDowned(ushort victimUserIndex, string attackerName, PigKillCause cause = PigKillCause.Unknown)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("v", (int)victimUserIndex);
        p.Set("att", attackerName ?? "");
        p.Set("dc", (int)cause);
        InvokeRpc("PR_Downed", (ushort)UserId.All, p);
    }

    public void SendRevive(ushort victimUserIndex)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("v", (int)victimUserIndex);
        InvokeRpc("PR_Revive", (ushort)UserId.All, p);
    }

    private void OnRpcTackle(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        int user = 0;
        p.Get("user", out user);

        PigFighter fighter = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)user);
        if (fighter != null && fighter.isNetworkRemote)
        {
            fighter.StartTackle();
        }
    }

    private void OnRpcAbility(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        int user = 0;
        int abilityVal = 0;
        p.Get("user", out user);
        p.Get("ab", out abilityVal);

        PigFighter fighter = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)user);
        if (fighter != null && fighter.isNetworkRemote)
        {
            if (p.Get("sq", out int shotSeq)) fighter.netShotSeq = shotSeq;
            if (abilityVal < 100 && p.Get("kx", out float ax) && p.Get("ky", out float ay) && p.Get("kz", out float az) &&
                p.Get("px", out float ox) && p.Get("py", out float oy) && p.Get("pz", out float oz) && p.Get("ry", out float oyaw))
            {
                fighter.SetShotOverride(new Vector3(ox, oy, oz), oyaw, new Vector3(ax, ay, az));
            }
            if (abilityVal >= 200)
                fighter.ActivateUltimateAbility();
            else if (abilityVal >= 100)
                fighter.ActivateSecondaryAbility();
            else
                fighter.ActivateSignatureAbility();
        }
    }

    private void OnRpcTakeDamage(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        int targetUser = 0;
        float dmg = 0f;
        float kx = 0f, ky = 0f, kz = 0f;
        float force = 0f;
        int attackerUser = 0;

        p.Get("t", out targetUser);
        p.Get("d", out dmg);
        p.Get("kx", out kx);
        p.Get("ky", out ky);
        p.Get("kz", out kz);
        p.Get("f", out force);
        p.Get("a", out attackerUser);
        p.Get("dc", out int cause);
        p.Get("blk", out bool blocked);

        PigFighter victim = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)targetUser);
        PigFighter attacker = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)attackerUser);

        if (victim != null)
        {
            Vector3 knockDir = new Vector3(kx, ky, kz);
            victim.TakeDamage(dmg, knockDir, force, attacker, fromNetwork: true, cause: (PigKillCause)cause, netBlocked: blocked);
        }
    }

    private void OnRpcEliminated(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (PigGame.Instance == null) return;
        int victimUser = 0;
        string attackerName = "An Opponent";

        p.Get("v", out victimUser);
        p.Get("att", out attackerName);
        bool hasCause = p.Get("dc", out int cause);

        // Only the Host (bots, departed players) or the pig's own player may eliminate it
        if (!IsAuthorityForFighter(fromUser, (ushort)victimUser)) return;

        PigFighter victim = PigGame.Instance.GetFighterByNetworkUserIndex((ushort)victimUser);
        if (victim != null && !victim.isEliminated)
        {
            victim.lastAttackerName = attackerName;
            if (hasCause) victim.lastDamageCause = (PigKillCause)cause;
            victim.EliminatePig(fromNetwork: true);
        }
        else if (victim != null && hasCause)
        {
            // This machine already eliminated its copy (from the killing hit or the bot sync): use the owner's cause
            PigGame.Instance.RefineEliminationFeed(victim, (PigKillCause)cause, attackerName);
        }
    }

    #endregion

    #region Outgoing Replication Senders

    private float statusPollTimer = 0f;
    private int aiBatchCursor = 0;                                  // next bot to send in the rotating AI batch
    private const int AI_BATCH_MAX_PER_PACKET = 8;    // Includes shield/bubble state; keep Relay packets compact
    private readonly List<PigFighter> aiSyncFighters = new List<PigFighter>(64);

    private void Update()
    {
        if (isRelayHost || isRelayClient)
        {
            PollRelayNetworkDriver();
        }

        ProcessMainThreadDirectPackets();

        // Check if Host timed out or closed game while we are connected as a client
        if (isDirectIpClient || (isRelayClient && !isRelayConnecting))
        {
            long lastTicks = Interlocked.Read(ref lastHostPacketTicks);
            if (lastTicks > 0 && (DateTime.UtcNow.Ticks - lastTicks) > TimeSpan.FromSeconds(10.0).Ticks)
            {
                KickLocalClientBecauseHostLeft("Host left the party — everyone was kicked to main menu");
                return;
            }
        }

        if (isInMatch && PigGame.Instance == null)
        {
            isInMatch = false;
        }

        if (isInMatch)
        {
            if (InRoom && PigGame.Instance != null)
            {
                posSyncTimer += Time.deltaTime;
                if (posSyncTimer >= POS_SYNC_INTERVAL)
                {
                    posSyncTimer = 0f;
                    SendLocalPositionSync();
                    if (IsHost)
                    {
                        SendHostAiPositionSync();
                        SendHostPosBatches();
                    }
                }
            }
        }

        if (isDirectIpHost || isRelayHost)
        {
            lobbyRosterBroadcastTimer += Time.deltaTime;
            if (lobbyRosterBroadcastTimer >= 1.5f)
            {
                lobbyRosterBroadcastTimer = 0f;
                BroadcastDirectIpLobbyRoster();
            }
        }

        if (isDirectIpHost)
        {
            long nowTicks = DateTime.UtcNow.Ticks;
            long timeoutTicks = TimeSpan.FromSeconds(12).Ticks;
            List<DirectIpClientConnection> timedOut = null;
            lock (directIpClientsLock)
            {
                for (int i = 0; i < directIpClients.Count; i++)
                {
                    var c = directIpClients[i];
                    if (c.isUdp && (nowTicks - c.lastPacketTicks) > timeoutTicks)
                    {
                        if (timedOut == null) timedOut = new List<DirectIpClientConnection>();
                        timedOut.Add(c);
                    }
                }
                if (timedOut != null)
                {
                    for (int i = 0; i < timedOut.Count; i++)
                    {
                        directIpClients.Remove(timedOut[i]);
                    }
                }
            }
            if (timedOut != null)
            {
                for (int i = 0; i < timedOut.Count; i++)
                {
                    lobbyPlayers.RemoveAll(p => p.index == timedOut[i].userIndex);
                    EliminateFighterOfDepartedPlayer(timedOut[i].userIndex);
                }
                BroadcastDirectIpLobbyRoster();
            }
        }

        statusPollTimer += Time.deltaTime;
        if (statusPollTimer >= 0.5f)
        {
            statusPollTimer = 0f;
            UpdateNetworkStatus();
        }
    }

    private void UpdateNetworkStatus()
    {
        if (isRelayConnecting)
        {
            status = NetworkStatus.Connecting;
            statusMessage = !string.IsNullOrEmpty(relayJoinCode)
                ? $"Connecting via Unity Relay (Code: {relayJoinCode})..."
                : "Allocating Unity Relay Server...";
            return;
        }

        if (isRelayHost)
        {
            status = NetworkStatus.Online;
            statusMessage = $"HOSTING VIA RELAY (CODE: {relayJoinCode}) • {lobbyPlayers.Count} Player(s)";
            return;
        }

        if (isRelayClient)
        {
            status = NetworkStatus.Online;
            statusMessage = $"CONNECTED VIA RELAY (CODE: {relayJoinCode}) • {lobbyPlayers.Count} Player(s)";
            return;
        }

        if (isDirectIpConnecting)
        {
            status = NetworkStatus.Connecting;
            statusMessage = $"Connecting to {connectedHostIp}:{activeDirectIpPort} (P2P)...";
            return;
        }

        if (isDirectIpHost)
        {
            status = NetworkStatus.Online;
            statusMessage = $"HOSTING P2P PARTY ({GetPrimaryShareIp()}:{activeDirectIpPort}) • {lobbyPlayers.Count} Player(s)";
            return;
        }

        if (isDirectIpClient)
        {
            status = NetworkStatus.Online;
            statusMessage = $"CONNECTED TO HOST {connectedHostIp}:{activeDirectIpPort} • {lobbyPlayers.Count} Player(s)";
            return;
        }

        status = NetworkStatus.Online;
        statusMessage = $"P2P & Relay Ready • Your IP: {GetPrimaryShareIp()}:{DEFAULT_DIRECT_IP_PORT}";
    }

    private void SendLocalPositionSync()
    {
        if (PigGame.Instance == null || PigGame.Instance.playerFighter == null) return;
        PigFighter me = PigGame.Instance.playerFighter;
        if (me.isEliminated || me.isBattleBusPassenger || !InRoom) return;

        Vector3 pos = me.transform.position;
        float ry = me.transform.eulerAngles.y;

        ProcedureParameters p = new ProcedureParameters();
        p.Set("u", (int)LocalUserIndex);
        p.Set("px", pos.x);
        p.Set("py", pos.y);
        p.Set("pz", pos.z);
        p.Set("ry", ry);
        p.Set("rx", me.lookPitch);
        // Real look direction from the crosshair ray: pitch always (deg, + = up), yaw only when it differs from the body
        Camera aimCam = Camera.main;
        if (aimCam != null)
        {
            Vector3 aimFwd = aimCam.transform.forward;
            p.Set("ap", Mathf.Asin(Mathf.Clamp(aimFwd.y, -1f, 1f)) * Mathf.Rad2Deg);
            float camYaw = aimCam.transform.eulerAngles.y;
            if (Mathf.Abs(Mathf.DeltaAngle(camYaw, ry)) > 1f) p.Set("ay", camYaw);
        }
        p.Set("sky", me.isSkydiving);
        p.Set("ff", me.isSkydiving && !me.isGliding);
        p.Set("tac", me.isTackling);
        p.Set("ram", me.isNitroRamming);
        p.Set("hp", me.currentHP);
        p.Set("isp", me.shieldPoints);
        p.Set("ibb", me.ItemBubbleRemaining);
        p.Set("isq", me.NextInventoryShieldSequence());
        p.Set("down", me.isDowned);
        p.Set("ride", me.ridingVehicle != null);
        p.Set("dhp", me.downedHealth);
        p.Set("spr", me.isSprinting);
        p.Set("sld", me.isSliding);
        p.Set("blk", me.isBlocking);
        p.Set("gbk", me.guardBroken);

        InvokeRpc("PR_PosSync", (ushort)UserId.All, p);
    }

    private void SendHostAiPositionSync()
    {
        if (!IsHost || !InRoom || PigGame.Instance == null) return;
        var all = PigGame.Instance.allFighters;
        if (all == null || all.Count == 0) return;

        aiSyncFighters.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] != null && all[i].isAI) aiSyncFighters.Add(all[i]);
        }
        int count = aiSyncFighters.Count;
        if (count == 0) return;

        // Half the bots go out each tick (~45ms), so every bot updates ~11 times/sec whatever the bot count.
        // Packets include at most AI_BATCH_MAX_PER_PACKET bots, including shield/bubble state,
        // to keep each UDP/Relay packet compact even with 49 bots.
        int perTick = (count + 1) / 2;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int sent = 0;
        while (sent < perTick)
        {
            int chunk = Mathf.Min(AI_BATCH_MAX_PER_PACKET, perTick - sent);
            StringBuilder sb = new StringBuilder(chunk * 50);
            for (int k = 0; k < chunk; k++)
            {
                PigFighter f = aiSyncFighters[aiBatchCursor % count];
                aiBatchCursor = (aiBatchCursor + 1) % count;

                Vector3 pos = f.transform.position;
                float ry = f.transform.eulerAngles.y;
                sb.Append(f.networkUserIndex).Append('|')
                  .Append(pos.x.ToString("F2", inv)).Append('|')
                  .Append(pos.y.ToString("F2", inv)).Append('|')
                  .Append(pos.z.ToString("F2", inv)).Append('|')
                  .Append(ry.ToString("F1", inv)).Append('|')
                  .Append(f.isSkydiving ? "1" : "0").Append('|')
                  .Append(f.isTackling ? "1" : "0").Append('|')
                  .Append(Mathf.CeilToInt(f.currentHP)).Append('|')
                  .Append(f.isEliminated ? "1" : "0").Append('|')
                  .Append(f.isBattleBusPassenger ? "1" : "0").Append('|')
                  .Append(f.isDowned ? "1" : "0").Append('|')
                  .Append(f.isSkydiving && !f.isGliding ? "1" : "0").Append('|')
                  .Append(f.shieldPoints.ToString("F2", inv)).Append('|')
                  .Append(f.ItemBubbleRemaining.ToString("F2", inv)).Append('|')
                  .Append(f.NextInventoryShieldSequence()).Append('|')
                  .Append((f.isBlocking ? 1 : 0) | (f.guardBroken ? 2 : 0)).Append(';');   // [15] block flags (older peers ignore)
            }
            sent += chunk;

            ProcedureParameters p = new ProcedureParameters();
            p.Set("aiBatch", sb.ToString());
            InvokeRpc("PR_AiBatchSync", (ushort)UserId.All, p);
        }
    }

    public void SendMatchEnded(int winnerTeamId, string winnerName)
    {
        if (!InRoom || !IsHost) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("winTeam", winnerTeamId);
        p.Set("winner", winnerName ?? "Champion");
        InvokeRpc("PR_MatchEnded", (ushort)UserId.All, p);
    }

    public void SendReturnToLobby()
    {
        isInMatch = false;
        lastLaunchedMatchSeed = -1;
        if (!InRoom) return;

        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)LocalUserIndex);
        InvokeRpc("PR_ReturnToLobby", (ushort)UserId.All, p);

        if (isDirectIpHost || isRelayHost)
        {
            BroadcastDirectIpLobbyRoster();
            StartCoroutine(RepeatReturnToLobbyBurstCoroutine());
        }
    }

    private IEnumerator RepeatReturnToLobbyBurstCoroutine()
    {
        for (int i = 0; i < 4; i++)
        {
            yield return new WaitForSecondsRealtime(0.12f);
            if ((!isDirectIpHost && !isRelayHost) || isInMatch) yield break;
            ProcedureParameters p = new ProcedureParameters();
            p.Set("user", (int)LocalUserIndex);
            InvokeRpc("PR_ReturnToLobby", (ushort)UserId.All, p);
            BroadcastDirectIpLobbyRoster();
        }
    }

    public void SendBusJump(ushort userIndex, Vector3 launchVel)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)userIndex);
        InvokeRpc("PR_BusJump", (ushort)UserId.All, p);
    }

    public void SendChestOpened(int chestIndex)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("idx", chestIndex);
        InvokeRpc("PR_ChestOpened", (ushort)UserId.All, p);
    }

    /// <summary>Team ping: broadcast and filtered by team on receive. type 99 removes the sender's ping with this id.</summary>
    public void SendPing(ushort userIndex, int pingType, int pingId, int targetId, Vector3 pos)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)userIndex);
        p.Set("t", pingType);
        p.Set("idx", pingId);
        p.Set("a", targetId);
        p.Set("px", pos.x);
        p.Set("py", pos.y);
        p.Set("pz", pos.z);
        InvokeRpc("PR_Ping", (ushort)UserId.All, p);
    }

    public void SendPlayerAttack(ushort userIndex)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)userIndex);
        InvokeRpc("PR_Tackle", (ushort)UserId.All, p);
    }

    public void SendPlayerAbility(ushort userIndex, int abilityType)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("user", (int)userIndex);
        p.Set("ab", abilityType);
        // Projectile / wave id counter before this cast, so every copy of its shots gets the same network id
        PigFighter caster = PigGame.Instance != null ? PigGame.Instance.GetFighterByNetworkUserIndex(userIndex) : null;
        if (caster != null) p.Set("sq", caster.netShotSeq);
        // Aimed [Q]: the exact shot (origin, body yaw, aim point) so every machine fires the same path
        if (caster != null && abilityType < 100 && caster.HasShotOverride)
        {
            Vector3 o = caster.ShotOrigin, a = caster.ShotAimPoint;
            p.Set("px", o.x); p.Set("py", o.y); p.Set("pz", o.z);
            p.Set("ry", caster.ShotYaw);
            p.Set("kx", a.x); p.Set("ky", a.y); p.Set("kz", a.z);
        }
        InvokeRpc("PR_Ability", (ushort)UserId.All, p);
    }

    public void SendPlayerDamage(ushort targetUserIndex, float damage, Vector3 knockbackDir, float knockbackForce, ushort attackerUserIndex,
        PigKillCause cause = PigKillCause.Unknown, bool blocked = false)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("t", (int)targetUserIndex);
        p.Set("d", damage);
        p.Set("kx", knockbackDir.x);
        p.Set("ky", knockbackDir.y);
        p.Set("kz", knockbackDir.z);
        p.Set("f", knockbackForce);
        p.Set("a", (int)attackerUserIndex);
        p.Set("dc", (int)cause);
        p.Set("blk", blocked);   // the victim's owner decided this hit was blocked: everyone applies the block reduction
        InvokeRpc("PR_TakeDamage", (ushort)UserId.All, p);
    }

    public void SendPlayerEliminated(ushort victimUserIndex, string attackerName, PigKillCause cause = PigKillCause.Unknown)
    {
        if (!InRoom) return;
        ProcedureParameters p = new ProcedureParameters();
        p.Set("v", (int)victimUserIndex);
        p.Set("att", attackerName ?? "An Opponent");
        p.Set("dc", (int)cause);
        InvokeRpc("PR_Eliminated", (ushort)UserId.All, p);
    }

    #endregion
}

/// <summary>
/// Automatic Local Wi-Fi / LAN Server Discovery (Minecraft / Left 4 Dead 2 style).
/// Broadcasts UDP beacons on port 47777 so any game on the same Wi-Fi automatically sees hosted servers in 1 click.
/// </summary>
public static class PigLanDiscovery
{
    public const int LAN_DISCOVERY_PORT = 47777;

    public class DiscoveredLanServer
    {
        public string hostName;
        public string roomName;
        public string ipAddress;
        public int port;
        public BattlePartyMode mode;
        public int playerCount;
        public DateTime lastSeen;
    }

    private static readonly ConcurrentDictionary<string, DiscoveredLanServer> discoveredServers = new ConcurrentDictionary<string, DiscoveredLanServer>(StringComparer.OrdinalIgnoreCase);
    private static volatile bool isBroadcasting = false;
    private static volatile bool isListening = false;
    private static Thread broadcastThread;
    private static Thread listenThread;
    private static Socket listenSocket;

    private static string broadcastHostName = "PigHost";
    private static string broadcastRoomName = "Pig Arena";
    private static int broadcastGamePort = 56599;
    private static BattlePartyMode broadcastMode = BattlePartyMode.Solo;
    private static int broadcastPlayers = 1;

    public static void StartBroadcasting(string hostName, string roomName, int gamePort, BattlePartyMode mode, int playerCount)
    {
        broadcastHostName = (hostName ?? "PigHost").Replace("|", "");
        broadcastRoomName = (roomName ?? "Pig Arena").Replace("|", "");
        broadcastGamePort = gamePort;
        broadcastMode = mode;
        broadcastPlayers = Mathf.Max(1, playerCount);

        if (isBroadcasting) return;
        isBroadcasting = true;

        broadcastThread = new Thread(BroadcastLoop)
        {
            IsBackground = true,
            Name = "PigLanBroadcastSender"
        };
        broadcastThread.Start();
    }

    public static void StopBroadcasting()
    {
        isBroadcasting = false;
    }

    private static void BroadcastLoop()
    {
        using (UdpClient udp = new UdpClient())
        {
            try
            {
                udp.EnableBroadcast = true;
            }
            catch {}

            IPEndPoint broadcastEp = new IPEndPoint(IPAddress.Broadcast, LAN_DISCOVERY_PORT);
            IPEndPoint multicastEp = new IPEndPoint(IPAddress.Parse("224.0.2.60"), LAN_DISCOVERY_PORT);

            while (isBroadcasting)
            {
                try
                {
                    int pCount = broadcastPlayers;
                    string lanIp = "127.0.0.1";
                    if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isDirectIpHost)
                    {
                        pCount = Mathf.Max(1, PigMultiplayerController.Instance.lobbyPlayers.Count);
                        broadcastMode = PigMultiplayerController.Instance.roomPartyMode;
                        lanIp = PigMultiplayerController.Instance.GetLanShareIp();
                    }

                    string payload = $"PIG_LAN_V1|{broadcastHostName}|{broadcastRoomName}|{broadcastGamePort}|{(int)broadcastMode}|{pCount}";
                    byte[] bytes = Encoding.UTF8.GetBytes(payload);

                    try { udp.Send(bytes, bytes.Length, broadcastEp); } catch {}
                    try { udp.Send(bytes, bytes.Length, multicastEp); } catch {}

                    // Also send directed subnet broadcast (e.g., 192.168.1.255:47777) for macOS/Windows multi-NIC reliability
                    if (!string.IsNullOrEmpty(lanIp) && !lanIp.StartsWith("127."))
                    {
                        int lastDot = lanIp.LastIndexOf('.');
                        if (lastDot > 0)
                        {
                            string subnetBroadcast = lanIp.Substring(0, lastDot + 1) + "255";
                            if (IPAddress.TryParse(subnetBroadcast, out IPAddress subAddr))
                            {
                                try { udp.Send(bytes, bytes.Length, new IPEndPoint(subAddr, LAN_DISCOVERY_PORT)); } catch {}
                            }
                        }
                    }
                }
                catch {}

                Thread.Sleep(1000);
            }
        }
    }

    public static void StartListening()
    {
        if (isListening) return;
        isListening = true;

        listenThread = new Thread(ListenLoop)
        {
            IsBackground = true,
            Name = "PigLanBroadcastListener"
        };
        listenThread.Start();
    }

    public static void StopListening()
    {
        isListening = false;
        try { listenSocket?.Close(); } catch {}
        listenSocket = null;
    }

    private static void ListenLoop()
    {
        try
        {
            listenSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            listenSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            listenSocket.Bind(new IPEndPoint(IPAddress.Any, LAN_DISCOVERY_PORT));

            try
            {
                listenSocket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                    new MulticastOption(IPAddress.Parse("224.0.2.60")));
            }
            catch {}

            byte[] buffer = new byte[2048];

            while (isListening)
            {
                try
                {
                    EndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);
                    int read = listenSocket.ReceiveFrom(buffer, ref remoteEp);
                    if (read > 0 && remoteEp is IPEndPoint senderIpEp)
                    {
                        string message = Encoding.UTF8.GetString(buffer, 0, read);
                        if (message.StartsWith("PIG_LAN_V1|", StringComparison.Ordinal))
                        {
                            string[] parts = message.Split('|');
                            if (parts.Length >= 6)
                            {
                                string hName = parts[1];
                                string rName = parts[2];
                                int.TryParse(parts[3], out int gPort);
                                int.TryParse(parts[4], out int modeVal);
                                int.TryParse(parts[5], out int pCount);

                                string senderIp = senderIpEp.Address.ToString();
                                if (gPort <= 0) gPort = 56599;

                                string key = $"{senderIp}:{gPort}";
                                discoveredServers[key] = new DiscoveredLanServer
                                {
                                    hostName = hName,
                                    roomName = rName,
                                    ipAddress = senderIp,
                                    port = gPort,
                                    mode = (BattlePartyMode)modeVal,
                                    playerCount = pCount,
                                    lastSeen = DateTime.UtcNow
                                };
                            }
                        }
                    }
                }
                catch (SocketException)
                {
                    if (!isListening) break;
                }
                catch {}
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigRoyale] LAN discovery listener error: " + ex.Message);
        }
        finally
        {
            try { listenSocket?.Close(); } catch {}
            listenSocket = null;
        }
    }

    public static List<DiscoveredLanServer> GetActiveServers()
    {
        DateTime cutoff = DateTime.UtcNow.AddSeconds(-3.5);
        List<DiscoveredLanServer> list = new List<DiscoveredLanServer>();

        foreach (var kv in discoveredServers)
        {
            if (kv.Value.lastSeen < cutoff)
            {
                discoveredServers.TryRemove(kv.Key, out _);
            }
            else
            {
                list.Add(kv.Value);
            }
        }
        return list;
    }

    public static DiscoveredLanServer GetFirstActiveServer()
    {
        var list = GetActiveServers();
        return list.Count > 0 ? list[0] : null;
    }
}
