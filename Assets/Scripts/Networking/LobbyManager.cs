using System;
using System.Collections.Generic;
using UnityEngine;

namespace PigRoyale.Networking
{
    /// <summary>
    /// Supported team modes for 20-player Pig Royale lobbies.
    /// </summary>
    public enum LobbyMode
    {
        Solo = 1,
        Duo = 2,
        Squad = 4
    }

    /// <summary>
    /// Lifecycle states of a Pig Royale match.
    /// </summary>
    public enum MatchState
    {
        WaitingForPlayers,
        Countdown,
        InProgress,
        MatchEnded
    }

    /// <summary>
    /// Lightweight metadata for a connected player in a P2P/tunneled lobby.
    /// </summary>
    [Serializable]
    public class LobbyPlayerInfo
    {
        public string PlayerId;
        public string DisplayName;
        public int TeamId;
        public bool IsHost;
        public bool IsAlive = true;
    }

    /// <summary>
    /// Manages 20-player lobbies (Solo/Duo/Squad), player spawning, match state transitions,
    /// and lightweight P2P/tunneled network synchronization hooks.
    /// </summary>
    public class LobbyManager : MonoBehaviour
    {
        public const int MaxPlayers = 20;

        [Header("Lobby Configuration")]
        [SerializeField] private LobbyMode currentMode = LobbyMode.Solo;
        [SerializeField] private int minPlayersToStart = 2;
        [SerializeField] private float countdownDuration = 5f;

        [Header("Spawning")]
        [SerializeField] private GameObject pigPlayerPrefab;
        [SerializeField] private Transform[] spawnPoints;

        // Lightweight P2P / tunneled transport sync hooks
        public event Action<LobbyPlayerInfo> OnPlayerJoined;
        public event Action<string> OnPlayerLeft;
        public event Action<MatchState> OnMatchStateChanged;
        public event Action<string, Vector3, Quaternion> OnNetworkSpawnRequested;
        public event Action<int> OnMatchWinnerDetermined;

        private readonly List<LobbyPlayerInfo> _players = new List<LobbyPlayerInfo>();
        private readonly Dictionary<string, GameObject> _spawnedPlayers = new Dictionary<string, GameObject>();

        private MatchState _currentState = MatchState.WaitingForPlayers;
        private float _countdownTimer;

        public LobbyMode CurrentMode => currentMode;
        public MatchState CurrentState => _currentState;
        public IReadOnlyList<LobbyPlayerInfo> Players => _players;

        private void Update()
        {
            if (_currentState == MatchState.Countdown)
            {
                _countdownTimer -= Time.deltaTime;
                if (_countdownTimer <= 0f)
                {
                    StartMatch();
                }
            }
        }

        /// <summary>
        /// Configures the lobby mode (Solo = 1, Duo = 2, Squad = 4) before match start.
        /// </summary>
        public void SetLobbyMode(LobbyMode mode)
        {
            if (_currentState != MatchState.WaitingForPlayers)
            {
                Debug.LogWarning("[LobbyManager] Cannot change mode after countdown/match has started.");
                return;
            }

            currentMode = mode;
            ReassignTeams();
        }

        /// <summary>
        /// Registers a player joining via P2P or tunneled relay.
        /// </summary>
        public bool TryAddPlayer(string playerId, string displayName, bool isHost = false)
        {
            if (_players.Count >= MaxPlayers)
            {
                Debug.LogWarning($"[LobbyManager] Lobby full ({MaxPlayers}/{MaxPlayers}).");
                return false;
            }

            if (_players.Exists(p => p.PlayerId == playerId))
            {
                return false;
            }

            int teamId = AssignTeamId(_players.Count);
            var info = new LobbyPlayerInfo
            {
                PlayerId = playerId,
                DisplayName = displayName,
                TeamId = teamId,
                IsHost = isHost,
                IsAlive = true
            };

            _players.Add(info);
            OnPlayerJoined?.Invoke(info);

            if (_currentState == MatchState.WaitingForPlayers && _players.Count >= minPlayersToStart)
            {
                BeginCountdown();
            }

            return true;
        }

        /// <summary>
        /// Removes a disconnected player and updates match win conditions.
        /// </summary>
        public void RemovePlayer(string playerId)
        {
            int removed = _players.RemoveAll(p => p.PlayerId == playerId);
            if (removed > 0)
            {
                if (_spawnedPlayers.TryGetValue(playerId, out GameObject instance) && instance != null)
                {
                    Destroy(instance);
                }
                _spawnedPlayers.Remove(playerId);
                OnPlayerLeft?.Invoke(playerId);

                if (_currentState == MatchState.InProgress)
                {
                    CheckWinCondition();
                }
            }
        }

        public void BeginCountdown()
        {
            if (_currentState != MatchState.WaitingForPlayers) return;
            _countdownTimer = countdownDuration;
            TransitionState(MatchState.Countdown);
        }

        public void StartMatch()
        {
            TransitionState(MatchState.InProgress);
            SpawnAllPlayers();
        }

        /// <summary>
        /// Marks a player as eliminated and checks if a single team remains.
        /// </summary>
        public void ReportPlayerEliminated(string playerId)
        {
            LobbyPlayerInfo player = _players.Find(p => p.PlayerId == playerId);
            if (player == null || !player.IsAlive) return;

            player.IsAlive = false;
            if (_currentState == MatchState.InProgress)
            {
                CheckWinCondition();
            }
        }

        private void SpawnAllPlayers()
        {
            if (pigPlayerPrefab == null)
            {
                Debug.LogWarning("[LobbyManager] Pig player prefab is not assigned.");
                return;
            }

            for (int i = 0; i < _players.Count; i++)
            {
                LobbyPlayerInfo player = _players[i];
                Vector3 spawnPos = GetSpawnPosition(i);
                Quaternion spawnRot = GetSpawnRotation(i);

                GameObject spawned = Instantiate(pigPlayerPrefab, spawnPos, spawnRot);
                spawned.name = $"PigPlayer_{player.DisplayName}_{player.TeamId}";
                _spawnedPlayers[player.PlayerId] = spawned;

                // Notify P2P/tunnel transport layer to replicate spawn
                OnNetworkSpawnRequested?.Invoke(player.PlayerId, spawnPos, spawnRot);
            }
        }

        private Vector3 GetSpawnPosition(int index)
        {
            if (spawnPoints != null && spawnPoints.Length > 0)
            {
                return spawnPoints[index % spawnPoints.Length].position;
            }
            float angle = (index / (float)MaxPlayers) * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(angle) * 15f, 1f, Mathf.Sin(angle) * 15f);
        }

        private Quaternion GetSpawnRotation(int index)
        {
            if (spawnPoints != null && spawnPoints.Length > 0)
            {
                return spawnPoints[index % spawnPoints.Length].rotation;
            }
            return Quaternion.identity;
        }

        private int AssignTeamId(int playerIndex)
        {
            int teamSize = Mathf.Max(1, (int)currentMode);
            return playerIndex / teamSize;
        }

        private void ReassignTeams()
        {
            for (int i = 0; i < _players.Count; i++)
            {
                _players[i].TeamId = AssignTeamId(i);
            }
        }

        private void CheckWinCondition()
        {
            HashSet<int> aliveTeams = new HashSet<int>();
            int lastTeam = -1;

            foreach (LobbyPlayerInfo player in _players)
            {
                if (player.IsAlive)
                {
                    aliveTeams.Add(player.TeamId);
                    lastTeam = player.TeamId;
                }
            }

            if (aliveTeams.Count <= 1)
            {
                TransitionState(MatchState.MatchEnded);
                OnMatchWinnerDetermined?.Invoke(lastTeam);
            }
        }

        private void TransitionState(MatchState nextState)
        {
            if (_currentState == nextState) return;
            _currentState = nextState;
            OnMatchStateChanged?.Invoke(_currentState);
        }
    }
}
