using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Oxide.Core;
using Oxide.Core.Configuration;
using Oxide.Core.Plugins;
using Oxide.Game.Rust.Cui;
using UnityEngine;

namespace Oxide.Plugins
{
    [Info("PaintballUltra", "Nodemcu1", "1.0.0")]
    [Description("AAA-quality paintball minigame system with tournament-ready UI.")]
    public class PaintballUltra : RustPlugin
    {
        [PluginReference] private Plugin ImageLibrary;
        [PluginReference] private Plugin ZoneManager;

        public static PaintballUltra Instance { get; private set; }

        private const string DataFileName = "PaintballUltra";
        private const string UiMain = "PB.Ultra.Main";
        private const string UiLobby = "PB.Ultra.Lobby";
        private const string UiVoting = "PB.Ultra.Voting";
        private const string UiClass = "PB.Ultra.Class";
        private const string UiShop = "PB.Ultra.Shop";
        private const string UiHud = "PB.Ultra.Hud";
        private const string UiKillFeed = "PB.Ultra.KillFeed";

        private readonly Dictionary<string, string> ImageLibraryUrls = new Dictionary<string, string>
        {
            ["pb_logo"] = "https://i.imgur.com/7hK2fYq.png",
            ["arena_alpha"] = "https://i.imgur.com/DRhWnJF.png",
            ["arena_beta"] = "https://i.imgur.com/xoX1N3n.png",
            ["arena_gamma"] = "https://i.imgur.com/OSHoD9B.png",
            ["class_rusher"] = "https://i.imgur.com/M3gQe2U.png",
            ["class_sniper"] = "https://i.imgur.com/i8gCE4b.png",
            ["class_tank"] = "https://i.imgur.com/Plb1h3X.png",
            ["kill_icon"] = "https://i.imgur.com/0oKe9Mv.png"
        };

        private readonly Dictionary<ulong, PlayerSession> sessions = new Dictionary<ulong, PlayerSession>();
        private readonly HashSet<ulong> readyPlayers = new HashSet<ulong>();
        private readonly Dictionary<ulong, WandSession> wandSessions = new Dictionary<ulong, WandSession>();
        private readonly Dictionary<ulong, Timer> regenTimers = new Dictionary<ulong, Timer>();
        private readonly Dictionary<ulong, Timer> zoneTimers = new Dictionary<ulong, Timer>();
        private readonly List<KillFeedEntry> killFeed = new List<KillFeedEntry>();
        private readonly Dictionary<ulong, string> votes = new Dictionary<ulong, string>();
        private readonly HashSet<ulong> zoneViewers = new HashSet<ulong>();

        private StoredData storedData;
        private DynamicConfigFile dataFile;

        private GameState currentState = GameState.Lobby;
        private GameMode currentMode = GameMode.TeamDeathmatch;
        private Timer stateTimer;
        private Timer hudTimer;
        private Timer flagTimer;

        private ArenaDefinition currentArena;
        private List<ArenaDefinition> voteOptions = new List<ArenaDefinition>();

        private FlagState teamAFlag;
        private FlagState teamBFlag;

        private ConfigData config;

        private enum GameState
        {
            Lobby,
            Voting,
            Warmup,
            Match,
            PostGame
        }

        private enum GameMode
        {
            TeamDeathmatch,
            CaptureTheFlag,
            FreeForAll,
            OneInTheChamber
        }

        private enum Team
        {
            None,
            Green,
            Orange
        }

        private enum WandMode
        {
            None,
            ArenaCorners,
            TeamASpawn,
            TeamBSpawn,
            TeamABase,
            TeamBBase
        }

        private class PlayerSession
        {
            public BasePlayer Player;
            public Team Team = Team.None;
            public string SelectedClass = "Rusher";
            public bool InMatch;
            public int Killstreak;
            public int MatchKills;
            public int MatchDeaths;
            public InventorySnapshot InventorySnapshot;
            public float LastDamageTime;
            public bool SpawnProtected;
            public float SpawnProtectionEnds;
        }

        private class KillFeedEntry
        {
            public string Message;
            public DateTime TimeStamp;
        }

        private class FlagState
        {
            public Team Team;
            public BaseEntity Entity;
            public ulong? CarrierId;
            public Vector3 HomePosition;
        }

        private class WandSession
        {
            public string ArenaId;
            public WandMode Mode;
            public Vector3? PendingCorner;
        }

        private class ConfigData
        {
            [JsonProperty(PropertyName = "Minimum Players")]
            public int MinimumPlayers = 2;

            [JsonProperty(PropertyName = "Lobby Duration Seconds")]
            public float LobbyDuration = 45f;

            [JsonProperty(PropertyName = "Voting Duration Seconds")]
            public float VotingDuration = 20f;

            [JsonProperty(PropertyName = "Warmup Duration Seconds")]
            public float WarmupDuration = 12f;

            [JsonProperty(PropertyName = "Match Duration Seconds")]
            public float MatchDuration = 600f;

            [JsonProperty(PropertyName = "Post Game Duration Seconds")]
            public float PostGameDuration = 15f;

            [JsonProperty(PropertyName = "Enable Health Regen")]
            public bool EnableHealthRegen = true;

            [JsonProperty(PropertyName = "Infinite Ammo")]
            public bool InfiniteAmmo = false;

            [JsonProperty(PropertyName = "Refill Ammo On Kill")]
            public bool RefillAmmoOnKill = true;

            [JsonProperty(PropertyName = "Default Game Mode")]
            public GameMode DefaultMode = GameMode.TeamDeathmatch;

            [JsonProperty(PropertyName = "Arenas")]
            public List<ArenaDefinition> Arenas = new List<ArenaDefinition>
            {
                new ArenaDefinition
                {
                    Id = "arena_alpha",
                    DisplayName = "Neon Grid",
                    ImageKey = "arena_alpha",
                    LobbySpawn = new Vector3(0f, 0f, 0f),
                    TeamASpawns = new List<Vector3> { new Vector3(5f, 0f, 5f) },
                    TeamBSpawns = new List<Vector3> { new Vector3(-5f, 0f, -5f) },
                    TeamABase = new Vector3(8f, 0f, 8f),
                    TeamBBase = new Vector3(-8f, 0f, -8f),
                    CornerA = new Vector3(20f, 0f, 20f),
                    CornerB = new Vector3(-20f, 0f, -20f)
                },
                new ArenaDefinition
                {
                    Id = "arena_beta",
                    DisplayName = "Quantum Pit",
                    ImageKey = "arena_beta",
                    LobbySpawn = new Vector3(0f, 0f, 0f),
                    TeamASpawns = new List<Vector3> { new Vector3(12f, 0f, 4f) },
                    TeamBSpawns = new List<Vector3> { new Vector3(-12f, 0f, -4f) },
                    TeamABase = new Vector3(14f, 0f, 4f),
                    TeamBBase = new Vector3(-14f, 0f, -4f),
                    CornerA = new Vector3(25f, 0f, 25f),
                    CornerB = new Vector3(-25f, 0f, -25f)
                },
                new ArenaDefinition
                {
                    Id = "arena_gamma",
                    DisplayName = "Circuit Dome",
                    ImageKey = "arena_gamma",
                    LobbySpawn = new Vector3(0f, 0f, 0f),
                    TeamASpawns = new List<Vector3> { new Vector3(6f, 0f, 14f) },
                    TeamBSpawns = new List<Vector3> { new Vector3(-6f, 0f, -14f) },
                    TeamABase = new Vector3(8f, 0f, 14f),
                    TeamBBase = new Vector3(-8f, 0f, -14f),
                    CornerA = new Vector3(30f, 0f, 30f),
                    CornerB = new Vector3(-30f, 0f, -30f)
                }
            };

            [JsonProperty(PropertyName = "Shop Items")]
            public List<ShopItem> ShopItems = new List<ShopItem>
            {
                new ShopItem
                {
                    Id = "neon_green",
                    DisplayName = "Neon Green Paint",
                    PaintChipCost = 150,
                    SkinId = 0
                },
                new ShopItem
                {
                    Id = "neon_orange",
                    DisplayName = "Neon Orange Paint",
                    PaintChipCost = 150,
                    SkinId = 0
                }
            };
        }

        private class ArenaDefinition
        {
            public string Id;
            public string DisplayName;
            public string ImageKey;
            public Vector3 LobbySpawn;
            public List<Vector3> TeamASpawns = new List<Vector3>();
            public List<Vector3> TeamBSpawns = new List<Vector3>();
            public Vector3 TeamABase;
            public Vector3 TeamBBase;
            public Vector3 CornerA;
            public Vector3 CornerB;
        }

        private class ShopItem
        {
            public string Id;
            public string DisplayName;
            public int PaintChipCost;
            public ulong SkinId;
        }

        private class StoredData
        {
            public Dictionary<ulong, PlayerRecord> Players = new Dictionary<ulong, PlayerRecord>();

            public StoredData Clone()
            {
                var clone = new StoredData();
                foreach (var pair in Players)
                {
                    clone.Players[pair.Key] = pair.Value.Clone();
                }
                return clone;
            }
        }

        private class PlayerRecord
        {
            public ulong UserId;
            public int PaintChips;
            public int Kills;
            public int Deaths;
            public int Wins;
            public int ShotsFired;
            public int ShotsHit;
            public List<string> UnlockedSkins = new List<string>();

            public PlayerRecord Clone()
            {
                return new PlayerRecord
                {
                    UserId = UserId,
                    PaintChips = PaintChips,
                    Kills = Kills,
                    Deaths = Deaths,
                    Wins = Wins,
                    ShotsFired = ShotsFired,
                    ShotsHit = ShotsHit,
                    UnlockedSkins = new List<string>(UnlockedSkins)
                };
            }
        }

        private class InventorySnapshot
        {
            public List<ItemData> Belt = new List<ItemData>();
            public List<ItemData> Wear = new List<ItemData>();
            public List<ItemData> Main = new List<ItemData>();
            public float Calories;
            public float Hydration;
        }

        private class ItemData
        {
            public string Shortname;
            public int Amount;
            public ulong Skin;
            public float Condition;
            public int Position;
            public List<ItemData> Contents = new List<ItemData>();
        }

        private void Init()
        {
            Instance = this;
            permission.RegisterPermission("paintballultra.admin", this);
            LoadConfigValues();
            LoadData();
            currentMode = config.DefaultMode;
        }

        private void OnServerInitialized()
        {
            LoadImages();
            SetState(GameState.Lobby);
        }

        private void OnPlayerInit(BasePlayer player)
        {
            if (player == null)
            {
                return;
            }

            GetSession(player);
            SnapshotInventory(player);

            switch (currentState)
            {
                case GameState.Voting:
                    ShowVotingUi(player);
                    break;
                default:
                    ShowLobbyUi(player);
                    break;
            }
        }

        private void Unload()
        {
            foreach (var player in BasePlayer.activePlayerList)
            {
                DestroyUi(player);
                RestoreInventory(player);
            }

            stateTimer?.Destroy();
            hudTimer?.Destroy();
            flagTimer?.Destroy();
            foreach (var zoneTimer in zoneTimers.Values)
            {
                zoneTimer?.Destroy();
            }
            SaveDataAsync();
        }

        private void LoadConfigValues()
        {
            config = Config.ReadObject<ConfigData>();
            if (config == null)
            {
                LoadDefaultConfig();
                config = Config.ReadObject<ConfigData>();
            }
        }

        protected override void LoadDefaultConfig()
        {
            config = new ConfigData();
            SaveConfig();
        }

        private void LoadData()
        {
            dataFile = Interface.Oxide.DataFileSystem.GetFile(DataFileName);
            try
            {
                storedData = dataFile.ReadObject<StoredData>();
            }
            catch
            {
                storedData = new StoredData();
            }
        }

        private void SaveDataAsync()
        {
            var snapshot = storedData.Clone();
            Task.Run(() => Interface.Oxide.DataFileSystem.WriteObject(DataFileName, snapshot));
        }

        private void LoadImages()
        {
            if (ImageLibrary == null)
            {
                PrintWarning("ImageLibrary not found, UI will use fallback labels.");
                return;
            }

            foreach (var pair in ImageLibraryUrls)
            {
                ImageLibrary.Call("AddImage", pair.Value, pair.Key);
            }
        }

        private PlayerSession GetSession(BasePlayer player)
        {
            if (player == null)
            {
                return null;
            }

            if (!sessions.TryGetValue(player.userID, out var session))
            {
                session = new PlayerSession { Player = player };
                sessions[player.userID] = session;
            }

            return session;
        }

        private PlayerRecord GetRecord(ulong userId)
        {
            if (!storedData.Players.TryGetValue(userId, out var record))
            {
                record = new PlayerRecord { UserId = userId };
                storedData.Players[userId] = record;
                SaveDataAsync();
            }

            return record;
        }

        private void SetState(GameState nextState)
        {
            if (currentState == nextState)
            {
                return;
            }

            stateTimer?.Destroy();
            currentState = nextState;

            switch (currentState)
            {
                case GameState.Lobby:
                    EnterLobby();
                    break;
                case GameState.Voting:
                    EnterVoting();
                    break;
                case GameState.Warmup:
                    EnterWarmup();
                    break;
                case GameState.Match:
                    EnterMatch();
                    break;
                case GameState.PostGame:
                    EnterPostGame();
                    break;
            }
        }

        private void EnterLobby()
        {
            readyPlayers.Clear();
            votes.Clear();
            voteOptions.Clear();
            currentArena = null;
            killFeed.Clear();
            StopHudUpdates();
            DestroyFlags();

            foreach (var session in sessions.Values)
            {
                session.InMatch = false;
                session.Team = Team.None;
                session.Killstreak = 0;
                session.MatchKills = 0;
                session.MatchDeaths = 0;
            }

            foreach (var player in BasePlayer.activePlayerList)
            {
                ShowLobbyUi(player);
            }

            stateTimer = timer.In(config.LobbyDuration, () =>
            {
                if (BasePlayer.activePlayerList.Count >= config.MinimumPlayers)
                {
                    SetState(GameState.Voting);
                }
                else
                {
                    EnterLobby();
                }
            });
        }

        private void EnterVoting()
        {
            voteOptions = config.Arenas.OrderBy(_ => UnityEngine.Random.value).Take(3).ToList();
            votes.Clear();

            foreach (var player in BasePlayer.activePlayerList)
            {
                ShowVotingUi(player);
            }

            stateTimer = timer.In(config.VotingDuration, () =>
            {
                var selected = voteOptions
                    .OrderByDescending(option => votes.Count(v => v.Value == option.Id))
                    .ThenBy(_ => UnityEngine.Random.value)
                    .FirstOrDefault();

                currentArena = selected ?? config.Arenas.FirstOrDefault();
                SetState(GameState.Warmup);
            });
        }

        private void EnterWarmup()
        {
            if (currentArena == null)
            {
                currentArena = config.Arenas.FirstOrDefault();
            }

            AssignTeams();
            PreparePlayersForMatch();
            stateTimer = timer.In(config.WarmupDuration, () => SetState(GameState.Match));
        }

        private void EnterMatch()
        {
            killFeed.Clear();
            StartHudUpdates();
            SpawnPlayersForMatch();

            if (currentMode == GameMode.CaptureTheFlag)
            {
                SpawnFlags();
            }

            stateTimer = timer.In(config.MatchDuration, () => SetState(GameState.PostGame));
        }

        private void EnterPostGame()
        {
            StopHudUpdates();
            DestroyFlags();
            AwardMatchResults();
            RestoreParticipants();

            foreach (var player in BasePlayer.activePlayerList)
            {
                ShowPostGameUi(player);
            }

            stateTimer = timer.In(config.PostGameDuration, () => SetState(GameState.Lobby));
        }

        private void AssignTeams()
        {
            var players = readyPlayers
                .Select(id => BasePlayer.FindByID(id))
                .Where(player => player != null && player.IsConnected)
                .ToList();

            if (currentMode == GameMode.FreeForAll || currentMode == GameMode.OneInTheChamber)
            {
                foreach (var player in players)
                {
                    GetSession(player).Team = Team.None;
                }
                return;
            }

            var shuffled = players.OrderBy(_ => UnityEngine.Random.value).ToList();
            for (var i = 0; i < shuffled.Count; i++)
            {
                var team = i % 2 == 0 ? Team.Green : Team.Orange;
                GetSession(shuffled[i]).Team = team;
            }
        }

        private void PreparePlayersForMatch()
        {
            foreach (var userId in readyPlayers.ToList())
            {
                var player = BasePlayer.FindByID(userId);
                if (player == null)
                {
                    continue;
                }

                var session = GetSession(player);
                session.InMatch = true;
                session.MatchKills = 0;
                session.MatchDeaths = 0;
                SnapshotInventory(player);
                TeleportToArenaLobby(player);
                GiveClassLoadout(player, session.SelectedClass);
            }
        }

        private void SpawnPlayersForMatch()
        {
            foreach (var userId in readyPlayers.ToList())
            {
                var player = BasePlayer.FindByID(userId);
                if (player == null)
                {
                    continue;
                }

                SpawnPlayer(player);
            }
        }

        private void SpawnPlayer(BasePlayer player)
        {
            var session = GetSession(player);
            var spawn = GetSpawnPoint(session.Team);
            player.RespawnAt(spawn, Quaternion.identity);
            GiveClassLoadout(player, session.SelectedClass);
            ApplySpawnProtection(player);

            if (currentMode == GameMode.OneInTheChamber)
            {
                player.health = 1f;
                player.SendNetworkUpdateImmediate();
                RestrictAmmo(player, 1);
            }
        }

        private Vector3 GetSpawnPoint(Team team)
        {
            if (currentArena == null)
            {
                return Vector3.zero;
            }

            if (team == Team.None)
            {
                var combined = new List<Vector3>();
                if (currentArena.TeamASpawns != null)
                {
                    combined.AddRange(currentArena.TeamASpawns);
                }
                if (currentArena.TeamBSpawns != null)
                {
                    combined.AddRange(currentArena.TeamBSpawns);
                }

                if (combined.Count > 0)
                {
                    return combined[UnityEngine.Random.Range(0, combined.Count)];
                }
            }

            var list = team == Team.Orange ? currentArena.TeamBSpawns : currentArena.TeamASpawns;
            if (list == null || list.Count == 0)
            {
                return currentArena.LobbySpawn;
            }

            return list[UnityEngine.Random.Range(0, list.Count)];
        }

        private void ApplySpawnProtection(BasePlayer player)
        {
            var session = GetSession(player);
            session.SpawnProtected = true;
            session.SpawnProtectionEnds = Time.realtimeSinceStartup + 3f;
            player.SendConsoleCommand("ddraw.sphere", 3f, new Color(0f, 1f, 0.7f, 0.7f), player.transform.position, 2f);
            timer.In(3f, () =>
            {
                session.SpawnProtected = false;
            });
        }

        private void StartHudUpdates()
        {
            hudTimer?.Destroy();
            hudTimer = timer.Every(1f, UpdateHud);
        }

        private void StopHudUpdates()
        {
            hudTimer?.Destroy();
            foreach (var player in BasePlayer.activePlayerList)
            {
                CuiHelper.DestroyUi(player, UiHud);
                CuiHelper.DestroyUi(player, UiKillFeed);
            }
        }

        private void UpdateHud()
        {
            var teamGreen = readyPlayers.Select(id => GetSession(BasePlayer.FindByID(id))).Count(session => session != null && session.Team == Team.Green);
            var teamOrange = readyPlayers.Select(id => GetSession(BasePlayer.FindByID(id))).Count(session => session != null && session.Team == Team.Orange);
            var total = Mathf.Max(1, teamGreen + teamOrange);
            var greenPct = teamGreen / (float)total;

            foreach (var userId in readyPlayers)
            {
                var player = BasePlayer.FindByID(userId);
                if (player == null)
                {
                    continue;
                }

                CuiHelper.DestroyUi(player, UiHud);
                CuiHelper.DestroyUi(player, UiKillFeed);
                var container = new CuiElementContainer();

                container.Add(new CuiPanel
                {
                    Image = { Color = "0.05 0.05 0.08 0.65" },
                    RectTransform = { AnchorMin = "0.35 0.96", AnchorMax = "0.65 0.99" }
                }, "Hud", UiHud);

                container.Add(new CuiPanel
                {
                    Image = { Color = "0.1 1 0.4 0.9" },
                    RectTransform = { AnchorMin = "0 0", AnchorMax = $"{greenPct} 1" }
                }, UiHud);

                container.Add(new CuiPanel
                {
                    Image = { Color = "1 0.5 0.1 0.9" },
                    RectTransform = { AnchorMin = $"{greenPct} 0", AnchorMax = "1 1" }
                }, UiHud);

                container.Add(new CuiLabel
                {
                    Text = { Text = $"TEAM BALANCE {teamGreen} / {teamOrange}", FontSize = 12, Align = TextAnchor.MiddleCenter, Color = "1 1 1 0.9" },
                    RectTransform = { AnchorMin = "0 0", AnchorMax = "1 1" }
                }, UiHud);

                var killContainer = new CuiElementContainer();
                var killPanel = new CuiPanel
                {
                    Image = { Color = "0 0 0 0" },
                    RectTransform = { AnchorMin = "0.73 0.72", AnchorMax = "0.98 0.95" }
                };
                killContainer.Add(killPanel, "Hud", UiKillFeed);

                var entries = killFeed.OrderByDescending(entry => entry.TimeStamp).Take(5).ToList();
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var yMin = 0.8f - i * 0.18f;
                    var yMax = yMin + 0.16f;
                    killContainer.Add(new CuiLabel
                    {
                        Text = { Text = entry.Message, FontSize = 12, Align = TextAnchor.MiddleRight, Color = "1 1 1 0.9" },
                        RectTransform = { AnchorMin = $"0 {yMin}", AnchorMax = $"1 {yMax}" }
                    }, UiKillFeed);
                }

                CuiHelper.AddUi(player, container);
                CuiHelper.AddUi(player, killContainer);
            }

            killFeed.RemoveAll(entry => (DateTime.UtcNow - entry.TimeStamp).TotalSeconds > 10);
        }

        private void SpawnFlags()
        {
            if (currentArena == null)
            {
                return;
            }

            DestroyFlags();
            teamAFlag = CreateFlag(Team.Green, currentArena.TeamABase);
            teamBFlag = CreateFlag(Team.Orange, currentArena.TeamBBase);

            flagTimer?.Destroy();
            flagTimer = timer.Every(1f, UpdateFlags);
        }

        private FlagState CreateFlag(Team team, Vector3 position)
        {
            var entity = GameManager.server.CreateEntity("assets/prefabs/deployable/lantern/lantern.deployed.prefab", position);
            if (entity != null)
            {
                entity.Spawn();
            }

            return new FlagState
            {
                Team = team,
                Entity = entity,
                HomePosition = position
            };
        }

        private void UpdateFlags()
        {
            if (teamAFlag == null || teamBFlag == null)
            {
                return;
            }

            UpdateFlag(teamAFlag, teamBFlag);
            UpdateFlag(teamBFlag, teamAFlag);
        }

        private void UpdateFlag(FlagState flag, FlagState enemyFlag)
        {
            if (flag.Entity == null)
            {
                return;
            }

            if (flag.CarrierId.HasValue)
            {
                var carrier = BasePlayer.FindByID(flag.CarrierId.Value);
                if (carrier == null || carrier.IsDead())
                {
                    ResetFlag(flag);
                    return;
                }

                if (Vector3.Distance(carrier.transform.position, enemyFlag.HomePosition) < 4f)
                {
                    AwardCapture(carrier, flag.Team);
                    ResetFlag(flag);
                    ResetFlag(enemyFlag);
                }
                return;
            }

            foreach (var userId in readyPlayers)
            {
                var player = BasePlayer.FindByID(userId);
                if (player == null)
                {
                    continue;
                }

                var session = GetSession(player);
                if (session.Team == flag.Team)
                {
                    continue;
                }

                if (Vector3.Distance(player.transform.position, flag.Entity.transform.position) < 2.5f)
                {
                    flag.CarrierId = player.userID;
                    flag.Entity.SetParent(player, "spine");
                    flag.Entity.transform.localPosition = new Vector3(0.2f, 0.4f, -0.3f);
                    break;
                }
            }
        }

        private void AwardCapture(BasePlayer player, Team team)
        {
            var session = GetSession(player);
            if (session == null)
            {
                return;
            }

            session.Killstreak += 1;
            var record = GetRecord(player.userID);
            record.PaintChips += 50;
            player.ChatMessage("Capture secured! +50 PaintChips");
            SaveDataAsync();
        }

        private void ResetFlag(FlagState flag)
        {
            flag.CarrierId = null;
            if (flag.Entity != null)
            {
                flag.Entity.SetParent(null);
                flag.Entity.transform.position = flag.HomePosition;
            }
        }

        private void DestroyFlags()
        {
            flagTimer?.Destroy();
            if (teamAFlag?.Entity != null)
            {
                teamAFlag.Entity.Kill();
            }
            if (teamBFlag?.Entity != null)
            {
                teamBFlag.Entity.Kill();
            }
            teamAFlag = null;
            teamBFlag = null;
        }

        private void AwardMatchResults()
        {
            var records = readyPlayers
                .Select(id => BasePlayer.FindByID(id))
                .Where(player => player != null)
                .Select(player => new { Player = player, Session = GetSession(player), Record = GetRecord(player.userID) })
                .ToList();

            Team winningTeam = Team.None;
            var topKills = records.Count > 0 ? records.Max(r => r.Session.MatchKills) : 0;
            if (currentMode == GameMode.TeamDeathmatch || currentMode == GameMode.CaptureTheFlag)
            {
                var greenKills = records.Where(r => r.Session.Team == Team.Green).Sum(r => r.Session.MatchKills);
                var orangeKills = records.Where(r => r.Session.Team == Team.Orange).Sum(r => r.Session.MatchKills);
                winningTeam = greenKills >= orangeKills ? Team.Green : Team.Orange;
            }

            foreach (var record in records)
            {
                if (currentMode == GameMode.FreeForAll || currentMode == GameMode.OneInTheChamber)
                {
                    if (record.Session.MatchKills == topKills && topKills > 0)
                    {
                        record.Record.Wins += 1;
                    }
                }
                else if (record.Session.Team == winningTeam)
                {
                    record.Record.Wins += 1;
                }

                record.Record.PaintChips += 100;
            }

            SaveDataAsync();
        }

        private void RestoreParticipants()
        {
            foreach (var userId in readyPlayers.ToList())
            {
                var player = BasePlayer.FindByID(userId);
                if (player == null)
                {
                    continue;
                }

                RestoreInventory(player);
                GetSession(player).InMatch = false;
            }

            readyPlayers.Clear();
        }

        private void ShowLobbyUi(BasePlayer player)
        {
            DestroyUi(player);
            var container = new CuiElementContainer();

            container.Add(new CuiPanel
            {
                Image = { Color = "0.05 0.05 0.08 0.85" },
                RectTransform = { AnchorMin = "0.25 0.2", AnchorMax = "0.75 0.8" }
            }, "Overlay", UiLobby);

            container.Add(new CuiLabel
            {
                Text = { Text = "PAINTBALL ULTRA", FontSize = 26, Align = TextAnchor.UpperCenter, Color = "0.1 1 0.6 1" },
                RectTransform = { AnchorMin = "0 0.85", AnchorMax = "1 1" }
            }, UiLobby);

            container.Add(new CuiLabel
            {
                Text = { Text = "Tournament Bracket", FontSize = 16, Align = TextAnchor.UpperLeft, Color = "1 1 1 0.8" },
                RectTransform = { AnchorMin = "0.06 0.7", AnchorMax = "0.4 0.84" }
            }, UiLobby);

            AddBracketLines(container, UiLobby);

            var playerList = string.Join("\n", BasePlayer.activePlayerList.Select(p => p.displayName).Take(12));
            container.Add(new CuiLabel
            {
                Text = { Text = playerList, FontSize = 12, Align = TextAnchor.UpperLeft, Color = "1 1 1 0.75" },
                RectTransform = { AnchorMin = "0.6 0.3", AnchorMax = "0.94 0.78" }
            }, UiLobby);

            container.Add(new CuiButton
            {
                Button = { Color = "0.1 1 0.6 0.85", Command = "pb.ready" },
                RectTransform = { AnchorMin = "0.35 0.08", AnchorMax = "0.65 0.18" },
                Text = { Text = "READY UP", FontSize = 16, Align = TextAnchor.MiddleCenter, Color = "0 0 0 1" }
            }, UiLobby);

            container.Add(new CuiButton
            {
                Button = { Color = "0.2 0.2 0.2 0.8", Command = "pb.class" },
                RectTransform = { AnchorMin = "0.08 0.08", AnchorMax = "0.28 0.18" },
                Text = { Text = "CLASS", FontSize = 14, Align = TextAnchor.MiddleCenter, Color = "1 1 1 0.9" }
            }, UiLobby);

            container.Add(new CuiButton
            {
                Button = { Color = "0.2 0.2 0.2 0.8", Command = "pb.shop" },
                RectTransform = { AnchorMin = "0.72 0.08", AnchorMax = "0.92 0.18" },
                Text = { Text = "SHOP", FontSize = 14, Align = TextAnchor.MiddleCenter, Color = "1 1 1 0.9" }
            }, UiLobby);

            CuiHelper.AddUi(player, container);
        }

        private void AddBracketLines(CuiElementContainer container, string parent)
        {
            container.Add(new CuiPanel
            {
                Image = { Color = "0.1 1 0.6 0.7" },
                RectTransform = { AnchorMin = "0.07 0.65", AnchorMax = "0.09 0.72" }
            }, parent);

            container.Add(new CuiPanel
            {
                Image = { Color = "1 0.5 0.1 0.7" },
                RectTransform = { AnchorMin = "0.07 0.58", AnchorMax = "0.25 0.6" }
            }, parent);

            container.Add(new CuiPanel
            {
                Image = { Color = "0.1 1 0.6 0.7" },
                RectTransform = { AnchorMin = "0.07 0.5", AnchorMax = "0.09 0.57" }
            }, parent);
        }

        private void ShowVotingUi(BasePlayer player)
        {
            DestroyUi(player);
            var container = new CuiElementContainer();

            container.Add(new CuiPanel
            {
                Image = { Color = "0.03 0.03 0.05 0.9" },
                RectTransform = { AnchorMin = "0.2 0.18", AnchorMax = "0.8 0.82" }
            }, "Overlay", UiVoting);

            container.Add(new CuiLabel
            {
                Text = { Text = "MAP VOTING", FontSize = 22, Align = TextAnchor.UpperCenter, Color = "0.1 1 0.6 1" },
                RectTransform = { AnchorMin = "0 0.85", AnchorMax = "1 1" }
            }, UiVoting);

            var slots = new[] { "0.1 0.2 0.35 0.7", "0.375 0.2 0.625 0.7", "0.65 0.2 0.9 0.7" };
            for (var i = 0; i < voteOptions.Count; i++)
            {
                var option = voteOptions[i];
                var anchors = slots[i].Split(' ');
                container.Add(new CuiPanel
                {
                    Image = { Color = "0.1 0.1 0.15 0.8" },
                    RectTransform = { AnchorMin = $"{anchors[0]} {anchors[1]}", AnchorMax = $"{anchors[2]} {anchors[3]}" }
                }, UiVoting);

                var image = GetImage(option.ImageKey);
                if (!string.IsNullOrEmpty(image))
                {
                    container.Add(new CuiElement
                    {
                        Parent = UiVoting,
                        Components =
                        {
                            new CuiRawImageComponent { Png = image, Color = "1 1 1 1" },
                            new CuiRectTransformComponent { AnchorMin = $"{anchors[0]} {anchors[1]}", AnchorMax = $"{anchors[2]} {anchors[3]}" }
                        }
                    });
                }

                container.Add(new CuiButton
                {
                    Button = { Color = "0.1 1 0.6 0.8", Command = $"pb.vote {option.Id}" },
                    RectTransform = { AnchorMin = $"{anchors[0]} {anchors[1]}", AnchorMax = $"{anchors[2]} {anchors[3]}" },
                    Text = { Text = option.DisplayName, FontSize = 14, Align = TextAnchor.LowerCenter, Color = "0 0 0 1" }
                }, UiVoting);
            }

            CuiHelper.AddUi(player, container);
        }

        private void ShowClassSelector(BasePlayer player)
        {
            DestroyUi(player);
            var container = new CuiElementContainer();

            container.Add(new CuiPanel
            {
                Image = { Color = "0.03 0.03 0.06 0.9" },
                RectTransform = { AnchorMin = "0.25 0.2", AnchorMax = "0.75 0.8" }
            }, "Overlay", UiClass);

            container.Add(new CuiLabel
            {
                Text = { Text = "CLASS SELECTOR", FontSize = 22, Align = TextAnchor.UpperCenter, Color = "0.1 1 0.6 1" },
                RectTransform = { AnchorMin = "0 0.85", AnchorMax = "1 1" }
            }, UiClass);

            AddClassButton(container, "Rusher", "class_rusher", "0.1 0.25 0.3 0.7");
            AddClassButton(container, "Sniper", "class_sniper", "0.35 0.25 0.55 0.7");
            AddClassButton(container, "Tank", "class_tank", "0.6 0.25 0.8 0.7");

            container.Add(new CuiButton
            {
                Button = { Color = "0.2 0.2 0.2 0.8", Command = "pb" },
                RectTransform = { AnchorMin = "0.4 0.08", AnchorMax = "0.6 0.16" },
                Text = { Text = "BACK", FontSize = 14, Align = TextAnchor.MiddleCenter, Color = "1 1 1 0.9" }
            }, UiClass);

            CuiHelper.AddUi(player, container);
        }

        private void AddClassButton(CuiElementContainer container, string className, string imageKey, string anchors)
        {
            var parts = anchors.Split(' ');
            container.Add(new CuiPanel
            {
                Image = { Color = "0.1 0.1 0.15 0.8" },
                RectTransform = { AnchorMin = $"{parts[0]} {parts[1]}", AnchorMax = $"{parts[2]} {parts[3]}" }
            }, UiClass);

            var image = GetImage(imageKey);
            if (!string.IsNullOrEmpty(image))
            {
                container.Add(new CuiElement
                {
                    Parent = UiClass,
                    Components =
                    {
                        new CuiRawImageComponent { Png = image, Color = "1 1 1 1" },
                        new CuiRectTransformComponent { AnchorMin = $"{parts[0]} {parts[1]}", AnchorMax = $"{parts[2]} {parts[3]}" }
                    }
                });
            }

            container.Add(new CuiButton
            {
                Button = { Color = "0.1 1 0.6 0.8", Command = $"pb.classselect {className}" },
                RectTransform = { AnchorMin = $"{parts[0]} {parts[1]}", AnchorMax = $"{parts[2]} {parts[3]}" },
                Text = { Text = className.ToUpperInvariant(), FontSize = 14, Align = TextAnchor.LowerCenter, Color = "0 0 0 1" }
            }, UiClass);
        }

        private void ShowShop(BasePlayer player)
        {
            DestroyUi(player);
            var container = new CuiElementContainer();
            container.Add(new CuiPanel
            {
                Image = { Color = "0.03 0.03 0.06 0.9" },
                RectTransform = { AnchorMin = "0.25 0.2", AnchorMax = "0.75 0.8" }
            }, "Overlay", UiShop);

            var record = GetRecord(player.userID);
            container.Add(new CuiLabel
            {
                Text = { Text = $"PAINTCHIPS: {record.PaintChips}", FontSize = 16, Align = TextAnchor.UpperLeft, Color = "0.1 1 0.6 1" },
                RectTransform = { AnchorMin = "0.05 0.85", AnchorMax = "0.6 0.95" }
            }, UiShop);

            var y = 0.7f;
            foreach (var item in config.ShopItems)
            {
                var owned = record.UnlockedSkins.Contains(item.Id);
                container.Add(new CuiLabel
                {
                    Text = { Text = $"{item.DisplayName} - {item.PaintChipCost} Chips", FontSize = 14, Align = TextAnchor.MiddleLeft, Color = "1 1 1 0.9" },
                    RectTransform = { AnchorMin = $"0.08 {y}", AnchorMax = $"0.7 {y + 0.08f}" }
                }, UiShop);

                container.Add(new CuiButton
                {
                    Button = { Color = owned ? "0.2 0.6 0.2 0.8" : "0.1 1 0.6 0.8", Command = owned ? "" : $"pb.buy {item.Id}" },
                    RectTransform = { AnchorMin = $"0.72 {y}", AnchorMax = $"0.92 {y + 0.08f}" },
                    Text = { Text = owned ? "OWNED" : "BUY", FontSize = 12, Align = TextAnchor.MiddleCenter, Color = "0 0 0 1" }
                }, UiShop);

                y -= 0.12f;
            }

            container.Add(new CuiButton
            {
                Button = { Color = "0.2 0.2 0.2 0.8", Command = "pb" },
                RectTransform = { AnchorMin = "0.4 0.08", AnchorMax = "0.6 0.16" },
                Text = { Text = "BACK", FontSize = 14, Align = TextAnchor.MiddleCenter, Color = "1 1 1 0.9" }
            }, UiShop);

            CuiHelper.AddUi(player, container);
        }

        private void ShowPostGameUi(BasePlayer player)
        {
            DestroyUi(player);
            var record = GetRecord(player.userID);
            var accuracy = record.ShotsFired > 0 ? (record.ShotsHit / (float)record.ShotsFired) * 100f : 0f;

            var container = new CuiElementContainer();
            container.Add(new CuiPanel
            {
                Image = { Color = "0.02 0.02 0.05 0.9" },
                RectTransform = { AnchorMin = "0.3 0.3", AnchorMax = "0.7 0.7" }
            }, "Overlay", UiMain);

            container.Add(new CuiLabel
            {
                Text = { Text = "MATCH COMPLETE", FontSize = 20, Align = TextAnchor.UpperCenter, Color = "0.1 1 0.6 1" },
                RectTransform = { AnchorMin = "0 0.75", AnchorMax = "1 0.9" }
            }, UiMain);

            container.Add(new CuiLabel
            {
                Text = { Text = $"Wins: {record.Wins}\nK/D: {GetKDRatio(record):0.00}\nAccuracy: {accuracy:0.0}%", FontSize = 14, Align = TextAnchor.UpperCenter, Color = "1 1 1 0.9" },
                RectTransform = { AnchorMin = "0.2 0.3", AnchorMax = "0.8 0.7" }
            }, UiMain);

            CuiHelper.AddUi(player, container);
        }

        private float GetKDRatio(PlayerRecord record)
        {
            return record.Deaths == 0 ? record.Kills : record.Kills / (float)record.Deaths;
        }

        private void DestroyUi(BasePlayer player)
        {
            CuiHelper.DestroyUi(player, UiMain);
            CuiHelper.DestroyUi(player, UiLobby);
            CuiHelper.DestroyUi(player, UiVoting);
            CuiHelper.DestroyUi(player, UiClass);
            CuiHelper.DestroyUi(player, UiShop);
            CuiHelper.DestroyUi(player, UiHud);
            CuiHelper.DestroyUi(player, UiKillFeed);
        }

        private string GetImage(string key)
        {
            if (ImageLibrary == null)
            {
                return null;
            }

            return ImageLibrary.Call<string>("GetImage", key);
        }

        private bool TryParseMode(string input, out GameMode mode)
        {
            mode = currentMode;
            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            switch (input.ToLowerInvariant())
            {
                case "tdm":
                case "teamdeathmatch":
                    mode = GameMode.TeamDeathmatch;
                    return true;
                case "ctf":
                case "capturetheflag":
                    mode = GameMode.CaptureTheFlag;
                    return true;
                case "ffa":
                case "freeforall":
                    mode = GameMode.FreeForAll;
                    return true;
                case "chamber":
                case "oneinthechamber":
                    mode = GameMode.OneInTheChamber;
                    return true;
                default:
                    return false;
            }
        }

        private void GiveClassLoadout(BasePlayer player, string className)
        {
            player.inventory.Strip();
            var items = new List<Item>();

            if (className.Equals("Sniper", StringComparison.OrdinalIgnoreCase))
            {
                items.Add(CreateWeapon("rifle.bolt"));
                items.Add(CreateWeapon("pistol.semiauto"));
                GiveArmor(player, 25);
            }
            else if (className.Equals("Tank", StringComparison.OrdinalIgnoreCase))
            {
                items.Add(CreateWeapon("lmg.m249"));
                GiveArmor(player, 60);
            }
            else
            {
                items.Add(CreateWeapon("smg.thompson"));
                GiveArmor(player, 35);
            }

            foreach (var item in items)
            {
                player.inventory.GiveItem(item);
            }
        }

        private Item CreateWeapon(string shortname)
        {
            var item = ItemManager.CreateByName(shortname, 1);
            if (item != null)
            {
                item.condition = item.maxCondition;
            }
            return item;
        }

        private void GiveArmor(BasePlayer player, int protection)
        {
            player.metabolism.calories.value = 500f;
            player.metabolism.hydration.value = 500f;
            if (protection > 0)
            {
                var helmet = ItemManager.CreateByName("metal.facemask", 1);
                var chest = ItemManager.CreateByName("metal.plate.torso", 1);
                if (helmet != null) player.inventory.GiveItem(helmet, player.inventory.containerWear);
                if (chest != null) player.inventory.GiveItem(chest, player.inventory.containerWear);
            }
        }

        private void RestrictAmmo(BasePlayer player, int ammo)
        {
            var weapon = player.GetActiveItem()?.GetHeldEntity() as BaseProjectile;
            if (weapon == null)
            {
                return;
            }

            weapon.primaryMagazine.contents = Mathf.Clamp(ammo, 0, weapon.primaryMagazine.capacity);
            weapon.SendNetworkUpdateImmediate();
        }

        private void SnapshotInventory(BasePlayer player)
        {
            var session = GetSession(player);
            if (session.InventorySnapshot != null)
            {
                return;
            }

            session.InventorySnapshot = new InventorySnapshot
            {
                Belt = SerializeContainer(player.inventory.containerBelt),
                Wear = SerializeContainer(player.inventory.containerWear),
                Main = SerializeContainer(player.inventory.containerMain),
                Calories = player.metabolism.calories.value,
                Hydration = player.metabolism.hydration.value
            };
        }

        private void RestoreInventory(BasePlayer player)
        {
            var session = GetSession(player);
            if (session?.InventorySnapshot == null)
            {
                return;
            }

            player.inventory.Strip();
            DeserializeContainer(player.inventory.containerBelt, session.InventorySnapshot.Belt);
            DeserializeContainer(player.inventory.containerWear, session.InventorySnapshot.Wear);
            DeserializeContainer(player.inventory.containerMain, session.InventorySnapshot.Main);
            player.metabolism.calories.value = session.InventorySnapshot.Calories;
            player.metabolism.hydration.value = session.InventorySnapshot.Hydration;
            player.SendNetworkUpdateImmediate();
            session.InventorySnapshot = null;
        }

        private List<ItemData> SerializeContainer(ItemContainer container)
        {
            var items = new List<ItemData>();
            if (container == null)
            {
                return items;
            }

            foreach (var item in container.itemList)
            {
                items.Add(SerializeItem(item));
            }

            return items;
        }

        private ItemData SerializeItem(Item item)
        {
            var data = new ItemData
            {
                Shortname = item.info.shortname,
                Amount = item.amount,
                Skin = item.skin,
                Condition = item.condition,
                Position = item.position
            };

            if (item.contents != null)
            {
                foreach (var content in item.contents.itemList)
                {
                    data.Contents.Add(SerializeItem(content));
                }
            }

            return data;
        }

        private void DeserializeContainer(ItemContainer container, List<ItemData> items)
        {
            if (container == null)
            {
                return;
            }

            foreach (var itemData in items)
            {
                var item = ItemManager.CreateByName(itemData.Shortname, itemData.Amount, itemData.Skin);
                if (item == null)
                {
                    continue;
                }

                item.condition = itemData.Condition;
                item.position = itemData.Position;
                item.MoveToContainer(container, item.position);

                if (itemData.Contents.Count > 0 && item.contents != null)
                {
                    foreach (var content in itemData.Contents)
                    {
                        var nested = ItemManager.CreateByName(content.Shortname, content.Amount, content.Skin);
                        if (nested == null)
                        {
                            continue;
                        }

                        nested.condition = content.Condition;
                        nested.position = content.Position;
                        nested.MoveToContainer(item.contents, nested.position);
                    }
                }
            }
        }

        private void TeleportToArenaLobby(BasePlayer player)
        {
            if (currentArena == null)
            {
                return;
            }

            player.Teleport(currentArena.LobbySpawn);
        }

        private void AddKillFeed(BasePlayer attacker, BasePlayer victim)
        {
            var icon = "[●]";
            killFeed.Add(new KillFeedEntry
            {
                Message = $"{attacker.displayName} {icon} {victim.displayName}",
                TimeStamp = DateTime.UtcNow
            });
        }

        private void HandleKillstreak(BasePlayer attacker)
        {
            var session = GetSession(attacker);
            if (session == null)
            {
                return;
            }

            session.Killstreak++;
            if (session.Killstreak == 3)
            {
                ActivateUav(attacker);
            }
            else if (session.Killstreak == 5)
            {
                attacker.health = attacker.MaxHealth();
                attacker.SendNetworkUpdateImmediate();
                attacker.ChatMessage("Stim Shot activated! Health restored.");
            }
            else if (session.Killstreak == 7)
            {
                attacker.ChatMessage("NUKE deployed. Match ending.");
                SetState(GameState.PostGame);
            }
        }

        private void ActivateUav(BasePlayer caller)
        {
            caller.ChatMessage("UAV online - enemy positions pinged for 10 seconds.");
            foreach (var userId in readyPlayers)
            {
                var player = BasePlayer.FindByID(userId);
                if (player == null)
                {
                    continue;
                }

                var session = GetSession(player);
                if (session.Team == GetSession(caller).Team)
                {
                    continue;
                }

                player.SendConsoleCommand("ddraw.text", 10f, new Color(1f, 0.2f, 0.2f, 1f), player.transform.position + Vector3.up * 2f, "ENEMY");
            }
        }

        private object OnEntityTakeDamage(BaseCombatEntity entity, HitInfo info)
        {
            if (entity == null || info == null)
            {
                return null;
            }

            var victim = entity as BasePlayer;
            if (victim == null)
            {
                return null;
            }

            var session = GetSession(victim);
            if (session != null && session.SpawnProtected)
            {
                if (Time.realtimeSinceStartup < session.SpawnProtectionEnds)
                {
                    return true;
                }
                session.SpawnProtected = false;
            }

            if (session != null && session.InMatch && config.EnableHealthRegen && currentMode != GameMode.OneInTheChamber)
            {
                session.LastDamageTime = Time.realtimeSinceStartup;
                StartRegenTimer(victim);
            }

            var attacker = info.InitiatorPlayer;
            if (attacker != null)
            {
                var attackerSession = GetSession(attacker);
                if (attackerSession != null && attackerSession.InMatch)
                {
                    var record = GetRecord(attacker.userID);
                    record.ShotsHit += 1;
                }
            }

            return null;
        }

        private object OnLoseCondition(Item item, float amount)
        {
            if (item == null)
            {
                return null;
            }

            var owner = item.GetOwnerPlayer();
            if (owner == null)
            {
                return null;
            }

            var session = GetSession(owner);
            if (session != null && session.InMatch)
            {
                return true;
            }

            return null;
        }

        private void StartRegenTimer(BasePlayer player)
        {
            if (player == null)
            {
                return;
            }

            if (regenTimers.TryGetValue(player.userID, out var timerRef))
            {
                timerRef.Destroy();
            }

            regenTimers[player.userID] = timer.In(5f, () =>
            {
                if (player == null || player.IsDead())
                {
                    return;
                }

                var session = GetSession(player);
                if (session == null)
                {
                    return;
                }

                if (Time.realtimeSinceStartup - session.LastDamageTime >= 5f)
                {
                    player.health = player.MaxHealth();
                    player.SendNetworkUpdateImmediate();
                }
            });
        }

        private void OnPlayerRespawned(BasePlayer player)
        {
            if (player == null)
            {
                return;
            }

            var session = GetSession(player);
            if (session != null && session.InMatch)
            {
                ApplySpawnProtection(player);
                GiveClassLoadout(player, session.SelectedClass);
                if (currentMode == GameMode.OneInTheChamber)
                {
                    player.health = 1f;
                    player.SendNetworkUpdateImmediate();
                    RestrictAmmo(player, 1);
                }
            }
        }

        private void OnPlayerDeath(BasePlayer player, HitInfo info)
        {
            if (player == null)
            {
                return;
            }

            var session = GetSession(player);
            if (session == null || !session.InMatch)
            {
                return;
            }

            session.Killstreak = 0;
            session.MatchDeaths += 1;
            var record = GetRecord(player.userID);
            record.Deaths += 1;

            var attacker = info?.InitiatorPlayer;
            if (attacker != null && attacker != player)
            {
                var attackerSession = GetSession(attacker);
                if (attackerSession != null && attackerSession.InMatch)
                {
                    var attackerRecord = GetRecord(attacker.userID);
                    attackerRecord.Kills += 1;
                    attackerSession.MatchKills += 1;
                    attackerRecord.PaintChips += 10;
                    HandleKillstreak(attacker);
                    AddKillFeed(attacker, player);
                    if (currentMode == GameMode.OneInTheChamber)
                    {
                        RestrictAmmo(attacker, 1);
                    }
                    else if (config.RefillAmmoOnKill)
                    {
                        RefillAmmo(attacker);
                    }
                }
            }

            SaveDataAsync();
        }

        private void RefillAmmo(BasePlayer player)
        {
            var weapon = player.GetActiveItem()?.GetHeldEntity() as BaseProjectile;
            if (weapon == null)
            {
                return;
            }

            weapon.primaryMagazine.contents = weapon.primaryMagazine.capacity;
            weapon.SendNetworkUpdateImmediate();
        }

        private void OnWeaponFired(BaseProjectile projectile, BasePlayer player)
        {
            if (player == null)
            {
                return;
            }

            var session = GetSession(player);
            if (session != null && session.InMatch)
            {
                var record = GetRecord(player.userID);
                record.ShotsFired += 1;
                if (config.InfiniteAmmo && currentMode != GameMode.OneInTheChamber)
                {
                    projectile.primaryMagazine.contents = projectile.primaryMagazine.capacity;
                    projectile.SendNetworkUpdateImmediate();
                }
            }
        }

        private void OnPlayerDisconnected(BasePlayer player, string reason)
        {
            if (player == null)
            {
                return;
            }

            RestoreInventory(player);
            readyPlayers.Remove(player.userID);
            sessions.Remove(player.userID);
            regenTimers.Remove(player.userID);
            wandSessions.Remove(player.userID);
            zoneViewers.Remove(player.userID);
            if (zoneTimers.TryGetValue(player.userID, out var zoneTimer))
            {
                zoneTimer.Destroy();
                zoneTimers.Remove(player.userID);
            }
            SaveDataAsync();
        }

        [ChatCommand("pb")]
        private void CmdMain(BasePlayer player, string command, string[] args)
        {
            ShowLobbyUi(player);
        }

        [ConsoleCommand("pb.ready")]
        private void CmdReady(ConsoleSystem.Arg arg)
        {
            var player = arg.Player();
            if (player == null)
            {
                return;
            }

            readyPlayers.Add(player.userID);
            SnapshotInventory(player);
            player.ChatMessage("You are ready for Paintball Ultra!");
        }

        [ConsoleCommand("pb.vote")]
        private void CmdVote(ConsoleSystem.Arg arg)
        {
            var player = arg.Player();
            if (player == null || arg.Args == null || arg.Args.Length == 0)
            {
                return;
            }

            var optionId = arg.Args[0];
            if (!voteOptions.Any(option => option.Id == optionId))
            {
                return;
            }

            votes[player.userID] = optionId;
            player.ChatMessage($"Vote locked for {optionId}.");
        }

        [ConsoleCommand("pb.class")]
        private void CmdClassMenu(ConsoleSystem.Arg arg)
        {
            var player = arg.Player();
            if (player == null)
            {
                return;
            }

            ShowClassSelector(player);
        }

        [ConsoleCommand("pb.classselect")]
        private void CmdClassSelect(ConsoleSystem.Arg arg)
        {
            var player = arg.Player();
            if (player == null || arg.Args == null || arg.Args.Length == 0)
            {
                return;
            }

            var session = GetSession(player);
            session.SelectedClass = arg.Args[0];
            player.ChatMessage($"Class set to {session.SelectedClass}.");
            ShowLobbyUi(player);
        }

        [ConsoleCommand("pb.shop")]
        private void CmdShop(ConsoleSystem.Arg arg)
        {
            var player = arg.Player();
            if (player == null)
            {
                return;
            }

            ShowShop(player);
        }

        [ConsoleCommand("pb.buy")]
        private void CmdBuy(ConsoleSystem.Arg arg)
        {
            var player = arg.Player();
            if (player == null || arg.Args == null || arg.Args.Length == 0)
            {
                return;
            }

            var item = config.ShopItems.FirstOrDefault(shopItem => shopItem.Id == arg.Args[0]);
            if (item == null)
            {
                return;
            }

            var record = GetRecord(player.userID);
            if (record.UnlockedSkins.Contains(item.Id))
            {
                player.ChatMessage("Already unlocked.");
                return;
            }

            if (record.PaintChips < item.PaintChipCost)
            {
                player.ChatMessage("Not enough PaintChips.");
                return;
            }

            record.PaintChips -= item.PaintChipCost;
            record.UnlockedSkins.Add(item.Id);
            SaveDataAsync();
            ShowShop(player);
            player.ChatMessage($"Unlocked {item.DisplayName}.");
        }

        [ChatCommand("pbmode")]
        private void CmdMode(BasePlayer player, string command, string[] args)
        {
            if (player == null || !permission.UserHasPermission(player.UserIDString, "paintballultra.admin"))
            {
                return;
            }

            if (args.Length == 0)
            {
                player.ChatMessage("Modes: tdm, ctf, ffa, chamber");
                return;
            }

            if (!TryParseMode(args[0], out var mode))
            {
                player.ChatMessage("Invalid mode. Use: tdm, ctf, ffa, chamber.");
                return;
            }

            currentMode = mode;
            player.ChatMessage($"Game mode set to {currentMode}.");
        }

        [ChatCommand("pbwand")]
        private void CmdWand(BasePlayer player, string command, string[] args)
        {
            if (player == null || !permission.UserHasPermission(player.UserIDString, "paintballultra.admin"))
            {
                return;
            }

            if (args.Length < 2)
            {
                player.ChatMessage("Usage: /pbwand <arenaId> <arena|spawna|spawnb|basea|baseb>");
                return;
            }

            var arenaId = args[0];
            var arena = config.Arenas.FirstOrDefault(a => a.Id == arenaId);
            if (arena == null)
            {
                player.ChatMessage("Arena not found.");
                return;
            }

            var mode = args[1].ToLowerInvariant();
            var session = new WandSession { ArenaId = arenaId };
            switch (mode)
            {
                case "arena":
                    session.Mode = WandMode.ArenaCorners;
                    break;
                case "spawna":
                    session.Mode = WandMode.TeamASpawn;
                    break;
                case "spawnb":
                    session.Mode = WandMode.TeamBSpawn;
                    break;
                case "basea":
                    session.Mode = WandMode.TeamABase;
                    break;
                case "baseb":
                    session.Mode = WandMode.TeamBBase;
                    break;
                default:
                    player.ChatMessage("Invalid mode.");
                    return;
            }

            wandSessions[player.userID] = session;
            player.ChatMessage($"Wand mode set to {session.Mode}. Use a hammer to mark points.");
        }

        private void OnPlayerAttack(BasePlayer attacker, HitInfo info)
        {
            if (attacker == null || info == null)
            {
                return;
            }

            if (!wandSessions.TryGetValue(attacker.userID, out var wandSession))
            {
                return;
            }

            var item = attacker.GetActiveItem();
            if (item == null || !item.info.shortname.Equals("hammer", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var arena = config.Arenas.FirstOrDefault(a => a.Id == wandSession.ArenaId);
            if (arena == null)
            {
                return;
            }

            var hitPosition = info.HitPositionWorld;
            switch (wandSession.Mode)
            {
                case WandMode.ArenaCorners:
                    if (!wandSession.PendingCorner.HasValue)
                    {
                        wandSession.PendingCorner = hitPosition;
                        attacker.ChatMessage("First corner set. Click the opposite corner.");
                    }
                    else
                    {
                        arena.CornerA = wandSession.PendingCorner.Value;
                        arena.CornerB = hitPosition;
                        wandSession.PendingCorner = null;
                        SaveConfig();
                        EnsureZone(arena);
                        attacker.ChatMessage("Arena corners saved.");
                    }
                    break;
                case WandMode.TeamASpawn:
                    arena.TeamASpawns.Add(hitPosition);
                    SaveConfig();
                    attacker.ChatMessage("Team Green spawn added.");
                    break;
                case WandMode.TeamBSpawn:
                    arena.TeamBSpawns.Add(hitPosition);
                    SaveConfig();
                    attacker.ChatMessage("Team Orange spawn added.");
                    break;
                case WandMode.TeamABase:
                    arena.TeamABase = hitPosition;
                    SaveConfig();
                    attacker.ChatMessage("Team Green base set.");
                    break;
                case WandMode.TeamBBase:
                    arena.TeamBBase = hitPosition;
                    SaveConfig();
                    attacker.ChatMessage("Team Orange base set.");
                    break;
            }
        }

        [ChatCommand("pbzones")]
        private void CmdZones(BasePlayer player, string command, string[] args)
        {
            if (player == null || !permission.UserHasPermission(player.UserIDString, "paintballultra.admin"))
            {
                return;
            }

            if (zoneViewers.Contains(player.userID))
            {
                zoneViewers.Remove(player.userID);
                if (zoneTimers.TryGetValue(player.userID, out var zoneTimer))
                {
                    zoneTimer.Destroy();
                    zoneTimers.Remove(player.userID);
                }
                player.ChatMessage("Zone visualization disabled.");
            }
            else
            {
                zoneViewers.Add(player.userID);
                player.ChatMessage("Zone visualization enabled.");
                if (zoneTimers.TryGetValue(player.userID, out var zoneTimer))
                {
                    zoneTimer.Destroy();
                }
                zoneTimers[player.userID] = timer.Every(1f, () => DrawZones(player));
            }
        }

        private void DrawZones(BasePlayer player)
        {
            if (player == null || !zoneViewers.Contains(player.userID))
            {
                return;
            }

            foreach (var arena in config.Arenas)
            {
                var center = (arena.CornerA + arena.CornerB) * 0.5f;
                var size = new Vector3(
                    Mathf.Abs(arena.CornerA.x - arena.CornerB.x),
                    Mathf.Abs(arena.CornerA.y - arena.CornerB.y),
                    Mathf.Abs(arena.CornerA.z - arena.CornerB.z));

                player.SendConsoleCommand("ddraw.sphere", 1f, new Color(0f, 1f, 0.6f, 0.4f), arena.TeamABase, 1.5f);
                player.SendConsoleCommand("ddraw.sphere", 1f, new Color(1f, 0.5f, 0.1f, 0.4f), arena.TeamBBase, 1.5f);
                foreach (var spawn in arena.TeamASpawns)
                {
                    player.SendConsoleCommand("ddraw.sphere", 1f, new Color(0f, 1f, 0.6f, 0.4f), spawn, 0.8f);
                }
                foreach (var spawn in arena.TeamBSpawns)
                {
                    player.SendConsoleCommand("ddraw.sphere", 1f, new Color(1f, 0.5f, 0.1f, 0.4f), spawn, 0.8f);
                }
                player.SendConsoleCommand("ddraw.box", 1f, new Color(0.1f, 0.9f, 1f, 0.2f), center, size);
            }
        }

        private void EnsureZone(ArenaDefinition arena)
        {
            if (ZoneManager == null)
            {
                return;
            }

            var center = (arena.CornerA + arena.CornerB) * 0.5f;
            var size = new Vector3(
                Mathf.Abs(arena.CornerA.x - arena.CornerB.x),
                Mathf.Abs(arena.CornerA.y - arena.CornerB.y),
                Mathf.Abs(arena.CornerA.z - arena.CornerB.z));

            var args = new[]
            {
                $"size:{size.x} {size.y} {size.z}",
                "eject:true",
                "undestr:true",
                "enter_message:Entering Paintball Arena",
                "leave_message:Leaving Paintball Arena"
            };

            ZoneManager.Call("CreateOrUpdateZone", arena.Id, args, center);
        }
    }
}
