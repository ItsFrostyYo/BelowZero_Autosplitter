using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Voxif.AutoSplitter;
using Voxif.Helpers.Unity;
using Voxif.IO;
using Voxif.Memory;
using ProcessModule = Voxif.Memory.ProcessModule;

namespace LiveSplit.BelowZero
{
    public class BelowZeroMemory : Memory
    {
        protected override string[] ProcessNames => new[] { "SubnauticaZero" };

        public BelowZeroSplit CurrentSplitToCheck { get; set; }

        private IMonoHelper mono;
        private readonly BelowZeroSettings settings;
        private UnityHelperTask unityTask;

        public bool startedTimerBefore;
        public bool isInMainMenu;
        public bool wasInMainMenu;
        public bool pointersInitialized;
        public DateTime? ProcessStartTimeUtc
        {
            get
            {
                try
                {
                    if (game?.Process == null || game.Process.HasExited)
                        return null;

                    return game.Process.StartTime.ToUniversalTime();
                }
                catch
                {
                    return null;
                }
            }
        }

        private GameVersion gameVersion = GameVersion.Oct2025;
        public GameVersion GameVersion => gameVersion;

        private const int inventoryCapacitySlots = 48;
        private const int maxInventoryTimeWithoutChangingMs = 1000;
        private const int maxBuilderMenuSelectionWindowMs = 3000;
        private const int minThrowSplitCooldownMs = 250;
        private const int maxBraceInteractionWindowMs = 120000;
        private const int feb2019MoveForwardButton = 19;
        private const int feb2019MoveRightButton = 22;
        private const int feb2019InputStateSize = 8;
        private const uint feb2019InputHeldFlag = 4;
        public readonly Dictionary<SplitName, Func<bool>> splitConditions;
        public readonly Dictionary<SplitName, Func<bool>> subConditions;

        private readonly Dictionary<TechType, InvChangeInfo> curPickUpCounts = new Dictionary<TechType, InvChangeInfo>();
        private readonly Dictionary<TechType, InvChangeInfo> curDropCounts = new Dictionary<TechType, InvChangeInfo>();
        private Dictionary<TechType, int> currentInventoryChanges = new Dictionary<TechType, int>();
        private readonly Stopwatch throwSplitCooldown = new Stopwatch();
        private readonly Stopwatch builderMenuSelectionWindow = new Stopwatch();
        private readonly Stopwatch braceInteractionWindow = new Stopwatch();
        private TechType lastThrowSplitTool = TechType.None;
        private TechType startedCraft = TechType.None;
        private TechType fallbackCompletedCraft = TechType.None;
        private TechType completedBuild = TechType.None;
        private TechType pendingBuilderCompletionTechType = TechType.None;
        private IntPtr trackedHoverpadConstructorPtr = IntPtr.Zero;
        private bool builderMenuSelectionPending;
        private bool braceReadyForCinematic;
        private bool craftAnalyticsInitialized;
        private bool hoverpadConstructingInitialized;
        private bool hoverpadConstructingOld;
        private bool inventoryInitialized;
        private bool blueprintsInitialized;
        private bool encyclopediaInitialized;
        private bool storyGoalsInitialized;
        private bool itemExchangerLaunchInitialized;
        private bool itemExchangerLaunchingOld;
        private bool sampleLaunchTriggered;
        private string sampleLaunchReaderStatus = string.Empty;

        private static readonly HashSet<string>
            richPresenceIgnoredStoryGoals =
                new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    "IntroRespawnLocation",
                    "Weather_IntroReboot"
                };

        // These two intro setup goals are emitted during the transition into
        // the opening cinematic. They should not make Rich Presence think the
        // player has progressed beyond the early loading state.
        public int RichPresenceCompletedStoryGoalCount =>
            storyGoalsInitialized
                ? completedStoryGoals.Count(
                    goal =>
                        !richPresenceIgnoredStoryGoals.Contains(
                            goal))
                : 0;

        // The game briefly enables/disables player input while transitioning
        // from the initial load into the opening cinematic. These two setup
        // goals identify that exact new-game window more reliably than input.
        // Once IntroComplete exists, this is no longer an intro-loading state.
        public bool IsIntroSetupTransitionActive =>
            storyGoalsInitialized &&
            !completedStoryGoals.Contains("IntroComplete") &&
            (completedStoryGoals.Contains("IntroRespawnLocation") ||
             completedStoryGoals.Contains("Weather_IntroReboot"));

        private string storyGoalReaderStatus = string.Empty;
        private string storyGoalReaderMode = string.Empty;
        private int storyGoalSlotsOffset;
        private bool storyGoalUsesStringArray;
        private int playerInventorySlotsUsed;
        private int playerInventorySlotsUsedOld;
        private int unityObjectCachedPtrOffset = 0x10;

        private volatile bool waitingForItemGroupItemsField;

        // During the first main menu, ItemGroup.items may not exist yet
        // because the Player has never been created. Pointer initialization
        // waits here until a save is loaded, which provides a useful signal
        // for the otherwise-undetectable initial main menu.
        public bool IsWaitingForItemGroupItemsField =>
            waitingForItemGroupItemsField;

        public Pointer<bool> IsIntroCinematicActive;
        private Pointer<bool> ApplicationIsQuitting;
        private Pointer<bool> AnimationPlaying;
        public Pointer<bool> IsLoadingScreenShowing;
        public Pointer<bool> IsPlayerJumping;
        private Pointer<bool> DeathScreenActive;
        public Pointer<bool> PlayerControllerInputEnabled;
        private Pointer<float> Health;
        private Pointer<MovementVector> MoveDirection;
        private Pointer<IntPtr> feb2019InputStates;
        private Pointer<IntPtr> feb2019ButtonBindings;
        private Pointer<bool> feb2019ScanningInput;
        private Pointer<bool> feb2019ClearInput;
        private bool feb2019HorizontalInputInitialized;
        private bool feb2019HorizontalInputOld;
        private Pointer<MovementVector> PlayerControllerVelocity;
        private Pointer<bool> BuilderMenuState;
        private Pointer<int> BuilderLastTechType;
        private Pointer<bool> CurrentSubIsBase;
        private Pointer<IntPtr> MainMenu;
        private Pointer<IntPtr> BuilderPrefab;
        public Pointer<IntPtr> PlayerMain;
        private Pointer<IntPtr> CurrentSub;
        private Pointer<IntPtr> CraftingMenu;
        private Pointer<IntPtr> craftedNodePtr;
        private Pointer<IntPtr> GuiHandActiveTarget;
        private Pointer<IntPtr> craftingAnalyticsEntriesPtr;
        private Pointer<IntPtr> knownTechPtr;
        private Pointer<IntPtr> encyclopediaPtr;
        private Pointer<bool> PDAIsInUse;
        private Pointer<IntPtr> PDAUI;
        private Pointer<bool> PDASelected;
        public Pointer<int> PDATab;
        private Pointer<int> CraftedNode;
        public StringPointer BiomeString;
        private StringPointer ActiveToolName;
        private Pointer<float> PlayerLastPositionX;
        private Pointer<float> PlayerLastPositionY;
        private Pointer<float> PlayerLastPositionZ;
        private Pointer<float> DirectPositionX;
        private Pointer<float> DirectPositionY;
        private Pointer<float> DirectPositionZ;
        private Pointer<IntPtr> completedStoryGoalsPtr;
        private Pointer<IntPtr> itemExchangerRocketsPtr;

        private Dictionary<TechType, int> PlayerInventory = new Dictionary<TechType, int>();
        private Dictionary<TechType, int> PlayerInventoryOld = new Dictionary<TechType, int>();
        private List<TechType> PlayerEquipment = new List<TechType>();
        private List<TechType> PlayerEquipmentOld = new List<TechType>();
        private List<TechType> KnownTech = new List<TechType>();
        private List<TechType> KnownTechOld = new List<TechType>();
        private List<EncyclopediaEntry> Encyclopedia = new List<EncyclopediaEntry>();
        private List<EncyclopediaEntry> EncyclopediaOld = new List<EncyclopediaEntry>();
        private readonly HashSet<string> completedStoryGoals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> newlyCompletedStoryGoals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<TechType, int> craftCounts = new Dictionary<TechType, int>();
        private readonly HashSet<TechType> suppressCraftCompletionFallback = new HashSet<TechType>();

        private IntPtr invKlass;
        private IntPtr equipmentKlass;
        private IntPtr icKlass;
        private IntPtr invStaticKlass;
        private IntPtr itemExchangerKlass;
        private int invStaticOffset;
        private int off_container;
        private int off_equipment;
        private int off_equippedCount;
        private int off_itemsDict;
        private int off_itemGroup_items;
        private int off_itemGroup_id;
        private int off_itemGroup_width;
        private int off_itemGroup_height;
        private int off_list_size;
        private int off_list_items;
        private int dict_off_entries;
        private int dict_off_version;
        private int hashset_off_slots;
        private int arr_off_len;
        private int arr_data_base;
        private int off_hoverpadConstructorField;
        private int off_hoverpadTerminalHoverpad;
        private int off_hoverpadConstructorConstructing;
        private int off_itemExchangerIsLaunching;

        // February 2019 ships the older Mono collection implementation. Its
        // Dictionary stores links, keys, and values in separate arrays rather
        // than in the combined Entry[] used by the later game versions.
        private const int legacyDictionaryLinksOffset = 0x18;
        private const int legacyDictionaryKeysOffset = 0x20;
        private const int legacyDictionaryValuesOffset = 0x28;
        private const int legacyDictionaryTouchedSlotsOffset = 0x30;
        private const int legacyDictionaryGenerationOffset = 0x50;
        private const int legacyHashSetLinksOffset = 0x18;
        private const int legacyHashSetSlotsOffset = 0x20;
        private const int legacyHashSetTouchedOffset = 0x28;
        private const int legacyHashSetGenerationOffset = 0x48;

        public BelowZeroMemory(Logger logger, BelowZeroSettings settings)
            : base(logger)
        {
            this.settings = settings;

            OnHook += () =>
            {
                logger.Log("OnHook: starting Below Zero memory initialization.");
                GetGameVersion();
                unityTask = new UnityHelperTask(game, logger);
                unityTask.Run(helper =>
                {
                    int attempt = 0;
                    while (!pointersInitialized && game?.Process != null && !game.Process.HasExited)
                    {
                        try
                        {
                            attempt++;
                            InitPointers(helper);
                        }
                        catch (OperationCanceledException)
                        {
                            logger.Log("Pointer initialization canceled.");
                            return;
                        }
                        catch (Exception ex)
                        {
                            pointersInitialized = false;
                            logger.Log(attempt == 1
                                ? $"Pointer initialization attempt {attempt} failed; retrying: {ex}"
                                : $"Pointer initialization attempt {attempt} failed; retrying: {ex.Message}");
                            System.Threading.Thread.Sleep(500);
                        }
                    }
                });
            };

            OnExit += () =>
            {
                logger.Log("OnExit: clearing Below Zero memory state.");
                pointersInitialized = false;
                gameVersion = GameVersion.Oct2025;
                ResetRunState();
                wasInMainMenu = false;
                isInMainMenu = false;
                storyGoalReaderStatus = string.Empty;
                storyGoalReaderMode = string.Empty;
                storyGoalSlotsOffset = 0;
                storyGoalUsesStringArray = false;
                waitingForItemGroupItemsField = false;
                DirectPositionX = null;
                DirectPositionY = null;
                DirectPositionZ = null;
                AnimationPlaying = null;
                IsIntroCinematicActive = null;
                ApplicationIsQuitting = null;
                PDAIsInUse = null;
                craftingAnalyticsEntriesPtr = null;
                off_hoverpadConstructorField = 0;
                off_hoverpadTerminalHoverpad = 0;
                off_hoverpadConstructorConstructing = 0;

                if (unityTask != null)
                {
                    unityTask.Dispose();
                    unityTask = null;
                }
            };

            subConditions = CreateSubConditions();
            splitConditions = CreateSplitConditions();
        }

        private Dictionary<SplitName, Func<bool>> CreateSubConditions()
        {
            return new Dictionary<SplitName, Func<bool>>
            {
                { SplitName.Inventory, IsInventorySubConditionMet },
                { SplitName.Blueprint, () => KnowsTech(((BlueprintSplit)CurrentSplitToCheck).Blueprint.ConvertTo<TechType>()) },
                { SplitName.Encyclopedia, () => Encyclopedia.Contains(((EncyclopediaSplit)CurrentSplitToCheck).Entry) },
                { SplitName.Artifact, () => Encyclopedia.Contains(((ArtifactSplit)CurrentSplitToCheck).Entry) },
                { SplitName.StoryGoal, () => HasCompletedStoryGoal(((StoryGoalSplit)CurrentSplitToCheck).Goal) },
                { SplitName.Achievement, () => HasEarnedAchievement(((AchievementSplit)CurrentSplitToCheck).Achievement) },
                { SplitName.Biome, IsBiomeSubConditionMet },
            };
        }

        private Dictionary<SplitName, Func<bool>> CreateSplitConditions()
        {
            return new Dictionary<SplitName, Func<bool>>
            {
                { SplitName.Inventory, IsInventorySplitTriggered },
                { SplitName.Blueprint, () => UnlockedTech(((BlueprintSplit)CurrentSplitToCheck).Blueprint.ConvertTo<TechType>()) },
                { SplitName.Encyclopedia, () => Encyclopedia.Contains(((EncyclopediaSplit)CurrentSplitToCheck).Entry) && !EncyclopediaOld.Contains(((EncyclopediaSplit)CurrentSplitToCheck).Entry) },
                { SplitName.Artifact, () => Encyclopedia.Contains(((ArtifactSplit)CurrentSplitToCheck).Entry) && !EncyclopediaOld.Contains(((ArtifactSplit)CurrentSplitToCheck).Entry) },
                { SplitName.StoryGoal, () => CompletedStoryGoal(((StoryGoalSplit)CurrentSplitToCheck).Goal) },
                { SplitName.Achievement, () => EarnedAchievement(((AchievementSplit)CurrentSplitToCheck).Achievement) },
                { SplitName.Biome, IsBiomeSplitTriggered },
                { SplitName.Craft, IsCraftSplitTriggered },
                { SplitName.Build, () => TryConsumeCompletedBuild(((BuildSplit)CurrentSplitToCheck).Craftable.ConvertTo<TechType>()) },
                { SplitName.EnterBaseSplit, () => CurrentSub.New != IntPtr.Zero && CurrentSub.Old == IntPtr.Zero && CurrentSubIsBase.New },
                { SplitName.ExitBaseSplit, () => CurrentSub.Old != IntPtr.Zero && CurrentSub.New == IntPtr.Zero && CurrentSubIsBase.Old },
                { SplitName.FullInventorySplit, IsInventoryFull },
                { SplitName.DeathSplit, PlayerDied },
                { SplitName.ThrowFlareSplit, () => InventoryItemRemovedOutsidePDA(TechType.Flare) },
                { SplitName.ThrowSnowballSplit, () => InventoryItemRemovedOutsidePDA(TechType.SnowBall) },
                { SplitName.PropulsionCannonDrownSplit, () => PlayerDied() && IsInsideBiomes(Biome.arctickelp_caveinner, Biome.arctickelp_caveouter) && KnowsTech(TechType.PropulsionCannon, TechType.PropulsionCannonBlueprint) },
                { SplitName.TwistyBridgesDeathSplit, () => PlayerDied() && IsInsideBiomes(Biome.twistyBridges, Biome.twistyBridges_Deep) },
                { SplitName.AcquireAlAnSplit, () => IsAnimationPlaying() && !string.IsNullOrEmpty(BiomeString.New) && BiomeString.New.StartsWith("Precursor_Sanctuary", StringComparison.OrdinalIgnoreCase) },
                { SplitName.BoosterTankDeathSplit, () => PlayerDied() && IsInsideBiome(Biome.purpleVents) && KnowsTech(TechType.SuitBoosterTank) },
                { SplitName.ArcticSpiresScanSplit, () => UnlockedTech(TechType.PrecursorNPCTissue) },
                { SplitName.ArcticSpiresDeathSplit, () => PlayerDied() && IsInsideBiome(Biome.ArcticSpiresCache) },
                { SplitName.ArcticSpiresTransitionSplit, () => TransitionedFromBiome(Biome.ArcticSpiresCache) },
                { SplitName.DeepLilypadsCacheScanSplit, () => UnlockedTech(TechType.PrecursorNPCSkeleton) },
                { SplitName.DeepLilypadCacheDeathSplit, () => PlayerDied() && IsInsideBiome(Biome.lilyPads_Deep_Cache) },
                { SplitName.DeepLilypadsCacheTransitionSplit, () => TransitionedFromBiome(Biome.lilyPads_Deep_Cache) },
                { SplitName.CrystalCavesCacheScanSplit, () => UnlockedTech(TechType.PrecursorNPCOrgans) },
                { SplitName.CrystalCavesCacheDeathSplit, () => PlayerDied() && IsInsideBiome(Biome.CrystalCave_Cache) },
                { SplitName.CrystalCavesCacheTransitionSplit, () => TransitionedFromBiome(Biome.CrystalCave_Cache) },
                { SplitName.CommenceStorageMediumFabricationSplit, () => CompletedStoryGoal(StoryGoal.OnFabricatePrecursorNPC) },
                { SplitName.AlAnTransferSplit, () => CompletedStoryGoal(StoryGoal.BeginPrecursorNPCTransfer) },
                { SplitName.AlAnTransferDeathSplit, () => PlayerDied() && IsInsideBiome(Biome.Precursor_Fabricator) },
                { SplitName.BraceSplit, IsBraceSplitTriggered },
                { SplitName.InsertHydraulicsFluidSplit, () => CompletedStoryGoal(StoryGoal.OnGlacialBasinBridgeItemInserted) },
                { SplitName.InsertTestOverrideModuleSplit, () => CompletedStoryGoal(StoryGoal.RadioTowerTOMConnected) },
                { SplitName.CureFrozenLeviathanSplit, () => CompletedStoryGoal(StoryGoal.OnFrozenCreatureAntidoteInserted) },
                { SplitName.IntroTriggerSplit, () => CompletedStoryGoal(StoryGoal.PDA_EmergencyMode) },
                { SplitName.SendSampleSplit, TryConsumeSampleLaunch },
            };
        }

        private bool IsInventorySubConditionMet()
        {
            ItemSplit split = (ItemSplit)CurrentSplitToCheck;
            TechType techType = split.Item.ConvertTo<TechType>();
            return !split.IsCount ? PlayerHasItem(techType) : GetPlayerItemCount(techType) == split.Count;
        }

        private bool IsBiomeSubConditionMet()
        {
            BiomeSplit split = (BiomeSplit)CurrentSplitToCheck;
            return split.Biomes.Biome1 == Biome.Any || IsInsideBiome(split.Biomes.Biome1);
        }

        private bool IsInventorySplitTriggered()
        {
            ItemSplit split = (ItemSplit)CurrentSplitToCheck;
            TechType techType = split.Item.ConvertTo<TechType>();
            int currentPickUpChange = curPickUpCounts.TryGetValue(techType, out InvChangeInfo pickUpInfo) ? pickUpInfo.Count : 0;
            int currentDropChange = curDropCounts.TryGetValue(techType, out InvChangeInfo dropInfo) ? dropInfo.Count : 0;

            if (!split.IsCount)
            {
                int currentChange = currentInventoryChanges.TryGetValue(techType, out int delta) ? delta : 0;
                return split.PickUp ? currentChange > 0 : currentChange < 0;
            }

            if (split.AlreadySplitInvChanging)
                return false;

            int change = split.PickUp ? currentPickUpChange : -currentDropChange;
            bool shouldSplit = change >= split.Count && change > 0;
            split.AlreadySplitInvChanging = shouldSplit;
            return shouldSplit;
        }

        private bool IsBiomeSplitTriggered()
        {
            BiomeSplit split = (BiomeSplit)CurrentSplitToCheck;
            return (split.Biomes.Biome1 == Biome.Any && split.Biomes.Biome2 == Biome.Any && BiomeString.Changed)
                || (split.Biomes.Biome1 == Biome.Any && IsInsideBiome(split.Biomes.Biome2) && BiomeString.Changed)
                || (split.Biomes.Biome2 == Biome.Any && WasInsideBiome(split.Biomes.Biome1) && BiomeString.Changed)
                || TransitionedBetweenBiomes(split.Biomes.Biome1, split.Biomes.Biome2);
        }

        private bool IsCraftSplitTriggered()
        {
            TechType techType = ((CraftSplit)CurrentSplitToCheck).Craftable.ConvertTo<TechType>();
            return TryConsumeStartedCraft(techType) || TryConsumeCompletedCraftFallback(techType);
        }

        public override bool Update()
        {
            if (!base.Update())
                return false;

            if (!pointersInitialized || game == null)
                return false;

            // Unity destroys the main-menu objects just before the process
            // exits. Do not treat that teardown as leaving the main menu or
            // update one-frame start triggers from partially destroyed state.
            if (IsApplicationQuitting)
                return true;

            UpdateMainMenuState();
            if (gameVersion == GameVersion.Feb2019 && isInMainMenu)
                return true;

            UpdateMemoryWatchers();
            return true;
        }

        private void UpdateMainMenuState()
        {
            wasInMainMenu = isInMainMenu;
            isInMainMenu = IsInMainMenu();
            if (isInMainMenu && !wasInMainMenu)
            {
                logger.Log("Main menu entered.");
                ResetRunState();
            }
            else if (!isInMainMenu && wasInMainMenu)
            {
                logger.Log("Left main menu.");
            }
        }

        private void UpdateMemoryWatchers()
        {
            HashSet<SplitName> usedSplitNames = GetUsedSplitNames();

            if (settings.StartEnabled || Needs(usedSplitNames, SplitName.Inventory, SplitName.FullInventorySplit, SplitName.ThrowFlareSplit, SplitName.ThrowSnowballSplit))
                UpdateInventory();

            if (Needs(usedSplitNames,
                SplitName.Blueprint,
                SplitName.PropulsionCannonDrownSplit,
                SplitName.BoosterTankDeathSplit,
                SplitName.ArcticSpiresScanSplit,
                SplitName.DeepLilypadsCacheScanSplit,
                SplitName.CrystalCavesCacheScanSplit))
                UpdateBlueprints();

            if (Needs(usedSplitNames,
                SplitName.DeathSplit,
                SplitName.PropulsionCannonDrownSplit,
                SplitName.TwistyBridgesDeathSplit,
                SplitName.BoosterTankDeathSplit,
                SplitName.ArcticSpiresDeathSplit,
                SplitName.DeepLilypadCacheDeathSplit,
                SplitName.CrystalCavesCacheDeathSplit,
                SplitName.AlAnTransferDeathSplit))
            {
                Health.ForceUpdate();
                DeathScreenActive.ForceUpdate();
            }

            if (Needs(usedSplitNames, SplitName.Encyclopedia, SplitName.Artifact))
                UpdateEncyclopedia();

            if (Needs(usedSplitNames, SplitName.EnterBaseSplit, SplitName.ExitBaseSplit))
            {
                CurrentSub.ForceUpdate();
                CurrentSubIsBase.ForceUpdate();
            }

            UpdateStoryGoals();

            if (Needs(usedSplitNames, SplitName.Craft))
            {
                TryInitializeCraftedNode();
                TryInitializeHoverpadOffsets();
                CaptureHoverpadConstructor();
            }

            if (Needs(usedSplitNames, SplitName.Craft, SplitName.Build))
                UpdateCraftAndBuildState();

            if (gameVersion == GameVersion.Feb2019
                && Needs(usedSplitNames, SplitName.SendSampleSplit))
                UpdateItemExchangerLaunchState();
        }

        private void GetGameVersion()
        {
            string fileVersion = game?.Process?.MainModule?.FileVersionInfo?.FileVersion;
            if (!string.IsNullOrEmpty(fileVersion)
                && fileVersion.StartsWith("2018.2.", StringComparison.Ordinal))
            {
                gameVersion = GameVersion.Feb2019;
                logger.Log($"Game version February 2019 ({fileVersion})");
                settings.SetGameVersion(gameVersion);
                return;
            }

            System.Diagnostics.ProcessModule firstModule = game.Process.Modules
                .Cast<System.Diagnostics.ProcessModule>()
                .FirstOrDefault();
            if (firstModule == null)
                return;

            int moduleLength = firstModule.ModuleMemorySize;
            switch (moduleLength)
            {
                case 671744:
                    gameVersion = GameVersion.Aug2021;
                    logger.Log("Game version August 2021");
                    break;

                case 675840:
                    gameVersion = GameVersion.Oct2025;
                    logger.Log("Game version October 2025");
                    break;

                default:
                    gameVersion = GameVersion.Oct2025;
                    MessageBox.Show(
                        $"Module length {moduleLength} does not match a version, defaulting to most recent (October 2025)",
                        "Below Zero Autosplitter",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    break;
            }

            settings.SetGameVersion(gameVersion);
        }

        private void InitPointers(IMonoHelper mono)
        {
            if (gameVersion == GameVersion.Feb2019)
            {
                InitFebruary2019Pointers(mono);
                return;
            }

            InitModernPointers(mono);
        }

        private void InitModernPointers(IMonoHelper mono)
        {
            this.mono = mono;
            logger.Log("Initializing unchanged 2021/2025 Below Zero pointers.");
            var ptrFactory = new MonoNestedPointerFactory(game, mono);
            var unity = (UnityHelperTask.UnityHelperBase)mono;

            InitializeVersionSpecificSignalPointers();
            InitializeApplicationQuitPointer(ptrFactory);

            if (AnimationPlaying == null)
            {
                AnimationPlaying = ptrFactory.Make<bool>("Player", "main", "_cinematicModeActive");
                logger.Log("Using Player._cinematicModeActive animation pointer.");
            }

            if (IsIntroCinematicActive == null)
            {
                IsIntroCinematicActive = AnimationPlaying;
                logger.Log("Using animation pointer as intro cinematic fallback.");
            }

            Pointer<IntPtr> sceneLoadingPtr = ptrFactory.Make<IntPtr>("uGUI", "_main", "loading");
            int off_isLoading = mono.GetFieldOffset(mono.FindClass("uGUI_SceneLoading"), "isLoading");
            IsLoadingScreenShowing = ptrFactory.Make<bool>(sceneLoadingPtr, off_isLoading);

            Pointer<IntPtr> liveMixinPtr = ptrFactory.Make<IntPtr>("Player", "main", "liveMixin");
            int off_health = mono.GetFieldOffset(mono.FindClass("LiveMixin"), "health");
            Health = ptrFactory.Make<float>(liveMixinPtr, off_health);

            invKlass = mono.FindClass("Inventory", mono.MainImage);
            equipmentKlass = mono.FindClass("Equipment", mono.MainImage);
            icKlass = mono.FindClass("ItemsContainer", mono.MainImage);

            invStaticKlass = invKlass;
            invStaticOffset = mono.GetFieldOffset(invKlass, "main");
            ResolveUnityObjectCachedPtrOffset(unity);

            off_container = unity.ResolveFieldOffsetByNameOrPredicate(invKlass, new[] { "_container" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "container"));
            off_equipment = unity.ResolveFieldOffsetByNameOrPredicate(invKlass, new[] { "_equipment" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "equipment"));
            off_equippedCount = unity.ResolveFieldOffsetByNameOrPredicate(equipmentKlass, new[] { "equippedCount" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "equippedCount"));
            off_itemsDict = unity.ResolveFieldOffsetByNameOrPredicate(icKlass, new[] { "_items" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "items"));

            IntPtr itemGroupKlass = mono.FindClass("ItemGroup", mono.MainImage);

            waitingForItemGroupItemsField = true;
            try
            {
                off_itemGroup_items =
                    unity.ResolveFieldOffsetByNameOrPredicate(
                        itemGroupKlass,
                        new[] { "items" },
                        name =>
                            UnityHelperTask.UnityNameUtil.NameHas(
                                name,
                                "items"));
            }
            finally
            {
                waitingForItemGroupItemsField = false;
            }

            off_itemGroup_id = unity.ResolveFieldOffsetByNameOrPredicate(itemGroupKlass, new[] { "id", "techType" }, name =>
            {
                string fieldName = name.ToLowerInvariant();
                return fieldName == "id" || fieldName.Contains("techtype");
            });
            off_itemGroup_width = unity.ResolveFieldOffsetByNameOrPredicate(itemGroupKlass, new[] { "width" }, name => string.Equals(name, "width", StringComparison.OrdinalIgnoreCase));
            off_itemGroup_height = unity.ResolveFieldOffsetByNameOrPredicate(itemGroupKlass, new[] { "height" }, name => string.Equals(name, "height", StringComparison.OrdinalIgnoreCase));

            IntPtr core = unity.TryFindImageOnce(
                "mscorlib",
                "mscorlib.dll",
                "System.Private.CoreLib",
                "System.Private.CoreLib.dll",
                "netstandard",
                "netstandard.dll");

            IntPtr listKlass = core != IntPtr.Zero ? unity.TryFindClassOnce("List`1", core) : IntPtr.Zero;
            off_list_size = 0x18;
            off_list_items = 0x10;
            if (listKlass != IntPtr.Zero)
            {
                int candSize = mono.GetFieldOffset(listKlass, "_size");
                if (candSize != 0)
                    off_list_size = candSize;

                int candItems = mono.GetFieldOffset(listKlass, "_items");
                if (candItems != 0)
                    off_list_items = candItems;
            }

            dict_off_entries = 0x18;
            dict_off_version = 0x10;
            arr_off_len = 0x18;
            arr_data_base = 0x20;

            if (core != IntPtr.Zero)
            {
                IntPtr dictKlass = unity.TryFindClassOnce("Dictionary`2", core);
                if (dictKlass != IntPtr.Zero)
                {
                    int entriesOffset = mono.GetFieldOffset(dictKlass, "entries");
                    if (entriesOffset == 0)
                        entriesOffset = mono.GetFieldOffset(dictKlass, "_entries");
                    if (entriesOffset != 0)
                        dict_off_entries = entriesOffset;

                    int versionOffset = mono.GetFieldOffset(dictKlass, "version");
                    if (versionOffset == 0)
                        versionOffset = mono.GetFieldOffset(dictKlass, "_version");
                    if (versionOffset != 0)
                        dict_off_version = versionOffset;
                }

                IntPtr hashSetKlass = unity.TryFindClassOnce("System.Collections.Generic.HashSet`1", core);
                hashset_off_slots = 0x18;
                if (hashSetKlass != IntPtr.Zero)
                {
                    int slotsOffset = unity.ResolveFieldOffsetByNameOrPredicate(
                        hashSetKlass,
                        new[] { "_slots", "m_slots", "slots" },
                        name => UnityHelperTask.UnityNameUtil.NameHas(name, "slots"));
                    if (slotsOffset != 0)
                        hashset_off_slots = slotsOffset;
                }
            }

            knownTechPtr = ptrFactory.Make<IntPtr>("KnownTech", "knownTech");
            encyclopediaPtr = ptrFactory.Make<IntPtr>("Player", "main", "encyclopedia");

            completedStoryGoalsPtr = ptrFactory.Make<IntPtr>(
                "Story.StoryGoalManager",
                "<main>k__BackingField",
                "completedGoals");

            IntPtr craftingAnalyticsKlass = mono.FindClass("CraftingAnalytics", mono.MainImage);
            int off_craftingAnalyticsEntries = mono.GetFieldOffset(craftingAnalyticsKlass, "entries");
            Pointer<IntPtr> craftingAnalyticsMainPtr = ptrFactory.Make<IntPtr>("CraftingAnalytics", "_main");
            craftingAnalyticsEntriesPtr = ptrFactory.Make<IntPtr>(craftingAnalyticsMainPtr, off_craftingAnalyticsEntries);
            MainMenu = ptrFactory.Make<IntPtr>("uGUI_MainMenu", "main");
            PlayerMain = ptrFactory.Make<IntPtr>("Player", "main");
            IntPtr playerKlass = mono.FindClass("Player", mono.MainImage);
            int off_currentSub = mono.GetFieldOffset(playerKlass, "_currentSub");
            CurrentSub = ptrFactory.Make<IntPtr>(PlayerMain, off_currentSub);
            int off_subRootIsBase = mono.GetFieldOffset(mono.FindClass("SubRoot", mono.MainImage), "isBase");
            CurrentSubIsBase = ptrFactory.Make<bool>(CurrentSub, off_subRootIsBase);
            int off_lastPosition = unity.ResolveFieldOffsetByNameOrPredicate(
                playerKlass,
                new[] { "lastPosition", "_lastPosition", "m_lastPosition" },
                name => UnityHelperTask.UnityNameUtil.NameHas(name, "lastPosition"));
            if (off_lastPosition != 0)
            {
                PlayerLastPositionX = ptrFactory.Make<float>(PlayerMain, off_lastPosition + 0x0);
                PlayerLastPositionY = ptrFactory.Make<float>(PlayerMain, off_lastPosition + 0x4);
                PlayerLastPositionZ = ptrFactory.Make<float>(PlayerMain, off_lastPosition + 0x8);
            }
            else
            {
                logger.Log("Player.lastPosition offset not found.");
            }

            BiomeString = ptrFactory.MakeString("Player", "main", "biomeString", 0x14);
            int off_playerPda = mono.GetFieldOffset(playerKlass, "pda");
            Pointer<IntPtr> playerPdaPtr = ptrFactory.Make<IntPtr>(PlayerMain, off_playerPda);
            int off_pdaIsInUse = mono.GetFieldOffset(mono.FindClass("PDA"), "<isInUse>k__BackingField");
            PDAIsInUse = ptrFactory.Make<bool>(playerPdaPtr, off_pdaIsInUse);
            PDATab = ptrFactory.Make<int>("uGUI_PDA", "<main>k__BackingField", "tabOpen");

            Pointer<IntPtr> craftingMenuRootPtr = ptrFactory.Make<IntPtr>("uGUI", "_main", "craftingMenu");
            int off_craftedNode = mono.GetFieldOffset(mono.FindClass("uGUI_CraftingMenu"), "craftedNode");
            Pointer<IntPtr> modernCraftedNodePtr = ptrFactory.Make<IntPtr>(craftingMenuRootPtr, off_craftedNode);

            const int off_nodeTechType = 0x34;
            logger.Log("Crafted node techType offset fixed at 0x34.");
            CraftedNode = ptrFactory.Make<int>(modernCraftedNodePtr, off_nodeTechType);

            int off_client = mono.GetFieldOffset(mono.FindClass("uGUI_CraftingMenu"), "_client");
            CraftingMenu = ptrFactory.Make<IntPtr>(craftingMenuRootPtr, off_client);

            MoveDirection = ptrFactory.Make<MovementVector>("GameInput", "moveDirection");

            Pointer<IntPtr> groundMotorPtr = ptrFactory.Make<IntPtr>("Player", "main", "groundMotor");
            int off_jumpState = mono.GetFieldOffset(mono.FindClass("GroundMotor"), "jumping");
            Pointer<IntPtr> jumpingStatePtr = ptrFactory.Make<IntPtr>(groundMotorPtr, off_jumpState);
            logger.Log("Jump state flag offset fixed at 0x24.");
            IsPlayerJumping = ptrFactory.Make<bool>(jumpingStatePtr, 0x24);

            DeathScreenActive = ptrFactory.Make<bool>("uGUI_PlayerDeath", "main", "active");

            Pointer<IntPtr> quickSlotsPtr = ptrFactory.Make<IntPtr>("Inventory", "main", "<quickSlots>k__BackingField");
            int off_activeToolName = mono.GetFieldOffset(mono.FindClass("QuickSlots"), "activeToolName");
            ActiveToolName = ptrFactory.MakeString(quickSlotsPtr, off_activeToolName, 0x14);

            Pointer<IntPtr> guiHandPtr = ptrFactory.Make<IntPtr>("Player", "main", "guiHand");
            int off_activeTarget = mono.GetFieldOffset(mono.FindClass("GUIHand"), "activeTarget");
            GuiHandActiveTarget = ptrFactory.Make<IntPtr>(guiHandPtr, off_activeTarget);

            Pointer<IntPtr> playerControllerPtr = ptrFactory.Make<IntPtr>("Player", "main", "<playerController>k__BackingField");
            int off_velocity = mono.GetFieldOffset(mono.FindClass("PlayerController"), "velocity");
            PlayerControllerVelocity = ptrFactory.Make<MovementVector>(playerControllerPtr, off_velocity);
            int off_inputEnabled = mono.GetFieldOffset(mono.FindClass("PlayerController"), "inputEnabled");
            PlayerControllerInputEnabled = ptrFactory.Make<bool>(playerControllerPtr, off_inputEnabled);

            IntPtr builderMenuKlass = mono.FindClass("uGUI_BuilderMenu", mono.MainImage);
            int off_builderMenuState = mono.GetFieldOffset(builderMenuKlass, "<state>k__BackingField");
            Pointer<IntPtr> builderMenuSingletonPtr = ptrFactory.Make<IntPtr>("uGUI_BuilderMenu", "singleton");
            BuilderMenuState = ptrFactory.Make<bool>(builderMenuSingletonPtr, off_builderMenuState);
            BuilderLastTechType = ptrFactory.Make<int>("Builder", "<lastTechType>k__BackingField");
            BuilderPrefab = ptrFactory.Make<IntPtr>("Builder", "prefab");

            IntPtr hoverpadKlass = mono.FindClass("Hoverpad", mono.MainImage);
            off_hoverpadConstructorField = mono.GetFieldOffset(hoverpadKlass, "constructor");

            IntPtr hoverpadTerminalKlass = mono.FindClass("GUI_HoverpadTerminal", mono.MainImage);
            off_hoverpadTerminalHoverpad = mono.GetFieldOffset(hoverpadTerminalKlass, "hoverpad");

            IntPtr hoverpadConstructorKlass = mono.FindClass("HoverpadConstructor", mono.MainImage);
            off_hoverpadConstructorConstructing = mono.GetFieldOffset(hoverpadConstructorKlass, "_constructing");

            pointersInitialized = true;
            logger.Log("2021/2025 pointers initialized using the pre-February-2019 path.");
        }

        private void InitFebruary2019Pointers(IMonoHelper mono)
        {
            this.mono = mono;
            logger.Log("Initializing February 2019 compatibility pointers.");
            var ptrFactory = new MonoNestedPointerFactory(game, mono);
            var unity = (UnityHelperTask.UnityHelperBase)mono;

            InitializeVersionSpecificSignalPointers();
            InitializeApplicationQuitPointer(ptrFactory);

            if (AnimationPlaying == null)
            {
                AnimationPlaying = ptrFactory.Make<bool>("Player", "main", "_cinematicModeActive");
                logger.Log("Using Player._cinematicModeActive animation pointer.");
            }

            if (IsIntroCinematicActive == null)
            {
                IsIntroCinematicActive = AnimationPlaying;
                logger.Log("Using animation pointer as intro cinematic fallback.");
            }

            Pointer<IntPtr> sceneLoadingPtr = ptrFactory.Make<IntPtr>("uGUI", "_main", "loading");
            int off_isLoading = mono.GetFieldOffset(mono.FindClass("uGUI_SceneLoading"), "isLoading");
            IsLoadingScreenShowing = ptrFactory.Make<bool>(sceneLoadingPtr, off_isLoading);

            Pointer<IntPtr> liveMixinPtr = ptrFactory.Make<IntPtr>("Player", "main", "liveMixin");
            int off_health = mono.GetFieldOffset(mono.FindClass("LiveMixin"), "health");
            Health = ptrFactory.Make<float>(liveMixinPtr, off_health);

            invKlass = mono.FindClass("Inventory", mono.MainImage);
            equipmentKlass = mono.FindClass("Equipment", mono.MainImage);
            icKlass = mono.FindClass("ItemsContainer", mono.MainImage);

            invStaticKlass = invKlass;
            invStaticOffset = mono.GetFieldOffset(invKlass, "main");
            ResolveUnityObjectCachedPtrOffset(unity);

            off_container = unity.ResolveFieldOffsetByNameOrPredicate(invKlass, new[] { "_container" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "container"));
            off_equipment = unity.ResolveFieldOffsetByNameOrPredicate(invKlass, new[] { "_equipment" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "equipment"));
            off_equippedCount = unity.ResolveFieldOffsetByNameOrPredicate(equipmentKlass, new[] { "equippedCount" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "equippedCount"));
            off_itemsDict = unity.ResolveFieldOffsetByNameOrPredicate(icKlass, new[] { "_items" }, name => UnityHelperTask.UnityNameUtil.NameHas(name, "items"));

            if (gameVersion == GameVersion.Feb2019)
            {
                // Feb2019's ItemGroup is a private nested Mono v1 class.
                // The Mono metadata lookup can hang on it, so use the stable
                // x64 object layout from this build instead.
                off_itemGroup_id = 0x10;
                off_itemGroup_width = 0x14;
                off_itemGroup_height = 0x18;
                off_itemGroup_items = 0x20;
                logger.Log("Using February 2019 ItemsContainer.ItemGroup layout.");
            }
            else
            {
                IntPtr itemGroupKlass = mono.FindClass("ItemGroup", mono.MainImage);

                waitingForItemGroupItemsField = true;
                try
                {
                    off_itemGroup_items =
                        unity.ResolveFieldOffsetByNameOrPredicate(
                            itemGroupKlass,
                            new[] { "items" },
                            name =>
                                UnityHelperTask.UnityNameUtil.NameHas(
                                    name,
                                    "items"));
                }
                finally
                {
                    waitingForItemGroupItemsField = false;
                }

                off_itemGroup_id = unity.ResolveFieldOffsetByNameOrPredicate(itemGroupKlass, new[] { "id", "techType" }, name =>
                {
                    string fieldName = name.ToLowerInvariant();
                    return fieldName == "id" || fieldName.Contains("techtype");
                });
                off_itemGroup_width = unity.ResolveFieldOffsetByNameOrPredicate(itemGroupKlass, new[] { "width" }, name => string.Equals(name, "width", StringComparison.OrdinalIgnoreCase));
                off_itemGroup_height = unity.ResolveFieldOffsetByNameOrPredicate(itemGroupKlass, new[] { "height" }, name => string.Equals(name, "height", StringComparison.OrdinalIgnoreCase));
            }

            off_list_size = 0x18;
            off_list_items = 0x10;
            dict_off_entries = 0x18;
            dict_off_version = gameVersion == GameVersion.Feb2019 ? legacyDictionaryGenerationOffset : 0x10;
            arr_off_len = 0x18;
            arr_data_base = 0x20;

            if (gameVersion == GameVersion.Feb2019)
            {
                hashset_off_slots = legacyHashSetSlotsOffset;
                logger.Log("Using February 2019 collection layouts.");
            }
            else
            {
                IntPtr core = unity.TryFindImageOnce(
                    "mscorlib",
                    "mscorlib.dll",
                    "System.Private.CoreLib",
                    "System.Private.CoreLib.dll",
                    "netstandard",
                    "netstandard.dll");

                IntPtr listKlass = core != IntPtr.Zero ? unity.TryFindClassOnce("List`1", core) : IntPtr.Zero;
                if (listKlass != IntPtr.Zero)
                {
                    int candSize = mono.GetFieldOffset(listKlass, "_size");
                    if (candSize != 0)
                        off_list_size = candSize;

                    int candItems = mono.GetFieldOffset(listKlass, "_items");
                    if (candItems != 0)
                        off_list_items = candItems;
                }

                if (core != IntPtr.Zero)
                {
                    IntPtr dictKlass = unity.TryFindClassOnce("Dictionary`2", core);
                    if (dictKlass != IntPtr.Zero)
                    {
                        int entriesOffset = unity.ResolveFieldOffsetByNameOrPredicate(
                            dictKlass,
                            new[] { "entries", "_entries" },
                            name => UnityHelperTask.UnityNameUtil.NameHas(name, "entries"));
                        if (entriesOffset != 0)
                            dict_off_entries = entriesOffset;

                        int versionOffset = unity.ResolveFieldOffsetByNameOrPredicate(
                            dictKlass,
                            new[] { "version", "_version" },
                            name => UnityHelperTask.UnityNameUtil.NameHas(name, "version"));
                        if (versionOffset != 0)
                            dict_off_version = versionOffset;
                    }

                    IntPtr hashSetKlass = unity.TryFindClassOnce("System.Collections.Generic.HashSet`1", core);
                    hashset_off_slots = 0x18;
                    if (hashSetKlass != IntPtr.Zero)
                    {
                        int slotsOffset = unity.ResolveFieldOffsetByNameOrPredicate(
                            hashSetKlass,
                            new[] { "_slots", "m_slots", "slots" },
                            name => UnityHelperTask.UnityNameUtil.NameHas(name, "slots"));
                        if (slotsOffset != 0)
                            hashset_off_slots = slotsOffset;
                    }
                }
            }

            knownTechPtr = ptrFactory.Make<IntPtr>("KnownTech", "knownTech");
            encyclopediaPtr = ptrFactory.Make<IntPtr>("Player", "main", "encyclopedia");

            completedStoryGoalsPtr = ptrFactory.Make<IntPtr>(
                "Story.StoryGoalManager",
                "<main>k__BackingField",
                "completedGoals");

            if (gameVersion != GameVersion.Feb2019)
            {
                IntPtr craftingAnalyticsKlass = mono.FindClass("CraftingAnalytics", mono.MainImage);
                int off_craftingAnalyticsEntries = mono.GetFieldOffset(craftingAnalyticsKlass, "entries");
                Pointer<IntPtr> craftingAnalyticsMainPtr = ptrFactory.Make<IntPtr>("CraftingAnalytics", "_main");
                craftingAnalyticsEntriesPtr = ptrFactory.Make<IntPtr>(craftingAnalyticsMainPtr, off_craftingAnalyticsEntries);
            }
            else
            {
                logger.Log("CraftingAnalytics is unavailable in February 2019; using crafting UI detection only.");
            }
            MainMenu = ptrFactory.Make<IntPtr>("uGUI_MainMenu", "main");
            PlayerMain = ptrFactory.Make<IntPtr>("Player", "main");
            IntPtr playerKlass = mono.FindClass("Player", mono.MainImage);
            int off_currentSub = mono.GetFieldOffset(playerKlass, "_currentSub");
            CurrentSub = ptrFactory.Make<IntPtr>(PlayerMain, off_currentSub);
            int off_subRootIsBase = mono.GetFieldOffset(mono.FindClass("SubRoot", mono.MainImage), "isBase");
            CurrentSubIsBase = ptrFactory.Make<bool>(CurrentSub, off_subRootIsBase);
            int off_lastPosition = unity.ResolveFieldOffsetByNameOrPredicate(
                playerKlass,
                new[] { "lastPosition", "_lastPosition", "m_lastPosition" },
                name => UnityHelperTask.UnityNameUtil.NameHas(name, "lastPosition"));
            if (off_lastPosition != 0)
            {
                PlayerLastPositionX = ptrFactory.Make<float>(PlayerMain, off_lastPosition + 0x0);
                PlayerLastPositionY = ptrFactory.Make<float>(PlayerMain, off_lastPosition + 0x4);
                PlayerLastPositionZ = ptrFactory.Make<float>(PlayerMain, off_lastPosition + 0x8);
            }
            else
            {
                logger.Log("Player.lastPosition offset not found.");
            }

            PDAUI = ptrFactory.Make<IntPtr>("uGUI_PDA", "<main>k__BackingField");
            PDATab = ptrFactory.Make<int>("uGUI_PDA", "<main>k__BackingField", "tabOpen");
            BiomeString = ptrFactory.MakeString("Player", "main", "biomeString", 0x14);
            if (gameVersion == GameVersion.Feb2019)
            {
                int off_pdaSelected = mono.GetFieldOffset(
                    mono.FindClass("uGUI_InputGroup", mono.MainImage),
                    "<selected>k__BackingField");
                PDASelected = ptrFactory.Make<bool>(PDAUI, off_pdaSelected);
                logger.Log("Using February 2019 uGUI_PDA.selected state for PDA open/close checks.");
            }
            else
            {
                int off_playerPda = mono.GetFieldOffset(playerKlass, "pda");
                Pointer<IntPtr> playerPdaPtr = ptrFactory.Make<IntPtr>(PlayerMain, off_playerPda);
                int off_pdaIsInUse = mono.GetFieldOffset(mono.FindClass("PDA"), "<isInUse>k__BackingField");
                PDAIsInUse = ptrFactory.Make<bool>(playerPdaPtr, off_pdaIsInUse);
            }

            Pointer<IntPtr> craftingMenuRootPtr = ptrFactory.Make<IntPtr>("uGUI", "_main", "craftingMenu");
            int off_craftedNode = mono.GetFieldOffset(mono.FindClass("uGUI_CraftingMenu"), "craftedNode");
            craftedNodePtr = ptrFactory.Make<IntPtr>(craftingMenuRootPtr, off_craftedNode);
            if (gameVersion == GameVersion.Feb2019)
            {
                int off_nodeTechType = mono.GetFieldOffset(mono.FindClass("uGUI_CraftNode"), "techType0");
                logger.Log($"Crafted node techType offset: 0x{off_nodeTechType:X}.");
                CraftedNode = ptrFactory.Make<int>(craftedNodePtr, off_nodeTechType);
            }
            else
            {
                // The modern builds use the private nested
                // uGUI_CraftingMenu.Node class. It may not enter Mono's class
                // cache until the crafting UI is first created, so resolve it
                // lazily instead of blocking all pointer initialization.
                TryInitializeCraftedNode();
            }

            int off_client = mono.GetFieldOffset(mono.FindClass("uGUI_CraftingMenu"), "_client");
            CraftingMenu = ptrFactory.Make<IntPtr>(craftingMenuRootPtr, off_client);

            if (gameVersion == GameVersion.Feb2019)
            {
                // This build computes GetMoveDirection() from its configurable
                // button bindings and has no static moveDirection field.
                feb2019InputStates = ptrFactory.Make<IntPtr>("GameInput", "inputStates");
                feb2019ButtonBindings = ptrFactory.Make<IntPtr>("GameInput", "buttonBindings");
                feb2019ScanningInput = ptrFactory.Make<bool>("GameInput", "scanningInput");
                feb2019ClearInput = ptrFactory.Make<bool>("GameInput", "clearInput");
                logger.Log("Using February 2019 GameInput binding state for horizontal input.");

                // LaunchButton calls ItemExchanger.StartLaunchSequence(), whose
                // coroutine sets isLaunching on its first step. Follow the
                // manager's standard static/instance pointer chain to the live
                // rockets rather than manually rebuilding that chain.
                itemExchangerRocketsPtr = ptrFactory.Make<IntPtr>(
                    "ItemExchangerManager",
                    "_main",
                    "allExchangerRockets");
                itemExchangerKlass = mono.FindClass("ItemExchanger", mono.MainImage);
                off_itemExchangerIsLaunching = mono.GetFieldOffset(itemExchangerKlass, "isLaunching");
                logger.Log(
                    $"February 2019 Bio Sample launch pointer initialized " +
                    $"(ItemExchanger=0x{itemExchangerKlass.ToInt64():X}, isLaunching=0x{off_itemExchangerIsLaunching:X}).");

            }
            else
            {
                MoveDirection = ptrFactory.Make<MovementVector>("GameInput", "moveDirection");
            }

            Pointer<IntPtr> groundMotorPtr = ptrFactory.Make<IntPtr>("Player", "main", "groundMotor");
            int off_jumpState = mono.GetFieldOffset(mono.FindClass("GroundMotor"), "jumping");
            Pointer<IntPtr> jumpingStatePtr = ptrFactory.Make<IntPtr>(groundMotorPtr, off_jumpState);
            logger.Log("Jump state flag offset fixed at 0x24.");
            IsPlayerJumping = ptrFactory.Make<bool>(jumpingStatePtr, 0x24);

            DeathScreenActive = ptrFactory.Make<bool>("uGUI_PlayerDeath", "main", "active");

            Pointer<IntPtr> quickSlotsPtr = ptrFactory.Make<IntPtr>("Inventory", "main", "<quickSlots>k__BackingField");
            int off_activeToolName = mono.GetFieldOffset(mono.FindClass("QuickSlots"), "activeToolName");
            ActiveToolName = ptrFactory.MakeString(quickSlotsPtr, off_activeToolName, 0x14);

            if (gameVersion != GameVersion.Feb2019)
            {
                Pointer<IntPtr> guiHandPtr = ptrFactory.Make<IntPtr>("Player", "main", "guiHand");
                int off_activeTarget = mono.GetFieldOffset(mono.FindClass("GUIHand"), "activeTarget");
                GuiHandActiveTarget = ptrFactory.Make<IntPtr>(guiHandPtr, off_activeTarget);
            }
            else
            {
                // GUIHand is a component in this build rather than a Player
                // field. It is only used by the optional hoverpad craft fallback.
                GuiHandActiveTarget = null;
                logger.Log("February 2019 has no Player.guiHand field; skipping hoverpad target tracking.");
            }

            Pointer<IntPtr> playerControllerPtr = ptrFactory.Make<IntPtr>("Player", "main", "<playerController>k__BackingField");
            int off_velocity = mono.GetFieldOffset(mono.FindClass("PlayerController"), "velocity");
            PlayerControllerVelocity = ptrFactory.Make<MovementVector>(playerControllerPtr, off_velocity);
            int off_inputEnabled = mono.GetFieldOffset(mono.FindClass("PlayerController"), "inputEnabled");
            PlayerControllerInputEnabled = ptrFactory.Make<bool>(playerControllerPtr, off_inputEnabled);

            IntPtr builderMenuKlass = mono.FindClass("uGUI_BuilderMenu", mono.MainImage);
            int off_builderMenuState = mono.GetFieldOffset(builderMenuKlass, "<state>k__BackingField");
            Pointer<IntPtr> builderMenuSingletonPtr = ptrFactory.Make<IntPtr>("uGUI_BuilderMenu", "singleton");
            BuilderMenuState = ptrFactory.Make<bool>(builderMenuSingletonPtr, off_builderMenuState);
            BuilderLastTechType = ptrFactory.Make<int>(
                "Builder",
                gameVersion == GameVersion.Feb2019 ? "constructableTechType" : "<lastTechType>k__BackingField");
            BuilderPrefab = ptrFactory.Make<IntPtr>("Builder", "prefab");

            if (gameVersion != GameVersion.Feb2019)
            {
                IntPtr hoverpadKlass = mono.FindClass("Hoverpad", mono.MainImage);
                off_hoverpadConstructorField = mono.GetFieldOffset(hoverpadKlass, "constructor");

                IntPtr hoverpadTerminalKlass = mono.FindClass("GUI_HoverpadTerminal", mono.MainImage);
                off_hoverpadTerminalHoverpad = mono.GetFieldOffset(hoverpadTerminalKlass, "hoverpad");

                IntPtr hoverpadConstructorKlass = mono.FindClass("HoverpadConstructor", mono.MainImage);
                off_hoverpadConstructorConstructing = mono.GetFieldOffset(hoverpadConstructorKlass, "_constructing");
            }
            else
            {
                logger.Log("February 2019 hoverpad crafting metadata will be resolved lazily when available.");
            }

            pointersInitialized = true;
            logger.Log("Pointers initialized");
        }

        private void InitializeApplicationQuitPointer(MonoNestedPointerFactory ptrFactory)
        {
            if (ApplicationIsQuitting != null)
                return;

            // This field is set directly by Language.OnApplicationQuit in all
            // three supported Below Zero builds.
            ApplicationIsQuitting = ptrFactory.Make<bool>("Language", "isQuitting");
        }

        private HashSet<SplitName> GetUsedSplitNames()
        {
            var usedSplitNames = new HashSet<SplitName>();
            if (settings?.Splits == null || settings.Splits.Count == 0)
                return usedSplitNames;

            foreach (var split in settings.Splits)
            {
                usedSplitNames.Add(split.SplitName);
                foreach (var conditionSplit in BelowZeroComponent.GetAllConditions(split))
                    usedSplitNames.Add(conditionSplit.SplitName);
            }

            return usedSplitNames;
        }

        private static bool Needs(HashSet<SplitName> usedSplitNames, params SplitName[] required) =>
            required.Any(usedSplitNames.Contains);

        private bool IsInMainMenu()
        {
            if (IsMainMenuPosition(DirectPositionX?.New ?? float.NaN, DirectPositionY?.New ?? float.NaN, DirectPositionZ?.New ?? float.NaN))
                return true;

            if (IsLiveManagedUnityObject(MainMenu.New))
                return true;

            return IsMainMenuPosition(PlayerLastPositionX?.New ?? float.NaN, PlayerLastPositionY?.New ?? float.NaN, PlayerLastPositionZ?.New ?? float.NaN);
        }

        private void UpdateBlueprints()
        {
            if (!TryReadKnownTech(out List<TechType> currentKnownTech))
                return;

            if (!blueprintsInitialized)
            {
                KnownTech = currentKnownTech;
                KnownTechOld = new List<TechType>(currentKnownTech);
                blueprintsInitialized = true;
                logger.Log($"Blueprint reader initialized ({KnownTech.Count} known TechTypes).");
                return;
            }

            KnownTechOld = KnownTech;
            KnownTech = currentKnownTech;
        }

        private bool TryReadKnownTech(out List<TechType> result)
        {
            result = new List<TechType>();
            IntPtr hashSetPtr = knownTechPtr?.New ?? IntPtr.Zero;
            if (hashSetPtr == IntPtr.Zero || hashset_off_slots == 0)
                return false;

            if (gameVersion == GameVersion.Feb2019)
                return TryReadLegacyKnownTech(hashSetPtr, out result);

            IntPtr slotsArr = game.Read<IntPtr>(hashSetPtr + hashset_off_slots);
            if (slotsArr == IntPtr.Zero)
                return false;

            int length = game.Read<int>(slotsArr + arr_off_len);
            if (length <= 0 || length > 100000)
                return false;

            const int slotStride = 0x0C;
            const int slotValueOffset = 0x08;
            IntPtr basePtr = slotsArr + arr_data_base;
            for (int i = 0; i < length; i++)
            {
                IntPtr slot = basePtr + i * slotStride;
                int hashCode = game.Read<int>(slot);
                if (hashCode < 0)
                    continue;

                int tech = game.Read<int>(slot + slotValueOffset);
                if (tech > 0 && tech <= (int)TechType.BaseMoonpoolExpansion)
                    result.Add((TechType)tech);
            }

            return result.Count > 0;
        }

        private bool TryReadLegacyKnownTech(IntPtr hashSetPtr, out List<TechType> result)
        {
            result = new List<TechType>();

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int generationBefore = game.Read<int>(hashSetPtr + legacyHashSetGenerationOffset);
                IntPtr linksArray = game.Read<IntPtr>(hashSetPtr + legacyHashSetLinksOffset);
                IntPtr slotsArray = game.Read<IntPtr>(hashSetPtr + legacyHashSetSlotsOffset);
                int touched = game.Read<int>(hashSetPtr + legacyHashSetTouchedOffset);

                if (!TryValidateLegacyParallelArrays(linksArray, slotsArray, touched, out int length))
                    return false;

                IntPtr links = linksArray + arr_data_base;
                IntPtr slots = slotsArray + arr_data_base;
                for (int i = 0; i < touched && i < length; i++)
                {
                    if (!IsLegacyCollectionSlotOccupied(links, i))
                        continue;

                    int tech = game.Read<int>(slots + i * sizeof(int));
                    if (tech > 0 && tech <= (int)TechType.BaseMoonpoolExpansion)
                        result.Add((TechType)tech);
                }

                int generationAfter = game.Read<int>(hashSetPtr + legacyHashSetGenerationOffset);
                if (generationAfter == generationBefore)
                    return true;

                result.Clear();
            }

            return false;
        }

        private void UpdateInventory()
        {
            InventorySnapshot inventorySnapshot = ReadInventorySnapshot();
            if (!inventorySnapshot.IsValid)
                return;

            List<TechType> equipmentTypes = ReadEquipmentTypes();

            if (!inventoryInitialized)
            {
                PlayerInventory = new Dictionary<TechType, int>(inventorySnapshot.Counts);
                PlayerInventoryOld = new Dictionary<TechType, int>(inventorySnapshot.Counts);
                playerInventorySlotsUsed = inventorySnapshot.SlotsUsed;
                playerInventorySlotsUsedOld = inventorySnapshot.SlotsUsed;
                PlayerEquipment = new List<TechType>(equipmentTypes);
                PlayerEquipmentOld = new List<TechType>(equipmentTypes);
                currentInventoryChanges = new Dictionary<TechType, int>();
                inventoryInitialized = true;
                logger.Log($"Inventory reader initialized ({PlayerInventory.Values.Sum()} items, {playerInventorySlotsUsed} occupied slots, {PlayerEquipment.Count} equipped items).");
                return;
            }

            PlayerInventoryOld = PlayerInventory;
            playerInventorySlotsUsedOld = playerInventorySlotsUsed;
            PlayerInventory = inventorySnapshot.Counts;
            playerInventorySlotsUsed = inventorySnapshot.SlotsUsed;
            PlayerEquipmentOld = PlayerEquipment;
            PlayerEquipment = equipmentTypes;

            Dictionary<TechType, int> changedItems = PlayerInventory.Keys
                .Union(PlayerInventoryOld.Keys)
                .Union(PlayerEquipment)
                .Union(PlayerEquipmentOld)
                .Select(key => new
                {
                    Key = key,
                    Delta = GetPlayerItemCount(key) - GetPlayerItemCountOld(key)
                })
                .Where(x => x.Delta != 0)
                .ToDictionary(x => x.Key, x => x.Delta);

            currentInventoryChanges = changedItems;

            foreach (var key in curPickUpCounts.Keys.ToList())
            {
                if (curPickUpCounts[key].ElapsedTime.ElapsedMilliseconds <= maxInventoryTimeWithoutChangingMs)
                    continue;

                var split = settings.Splits.OfType<ItemSplit>().FirstOrDefault(s => s.Item.ConvertTo<TechType>() == key);
                if (split != null)
                    split.AlreadySplitInvChanging = false;

                curPickUpCounts.Remove(key);
            }

            foreach (var key in curDropCounts.Keys.ToList())
            {
                if (curDropCounts[key].ElapsedTime.ElapsedMilliseconds <= maxInventoryTimeWithoutChangingMs)
                    continue;

                var split = settings.Splits.OfType<ItemSplit>().FirstOrDefault(s => s.Item.ConvertTo<TechType>() == key);
                if (split != null)
                    split.AlreadySplitInvChanging = false;

                curDropCounts.Remove(key);
            }

            foreach (var changedItem in changedItems)
            {
                if (changedItem.Value > 0)
                    HandleChange(curPickUpCounts, changedItem.Key, changedItem.Value);
                else
                    HandleChange(curDropCounts, changedItem.Key, changedItem.Value);
            }

            void HandleChange(Dictionary<TechType, InvChangeInfo> dict, TechType key, int amount)
            {
                if (dict.TryGetValue(key, out var info))
                {
                    info.Count += amount;
                    info.ElapsedTime.Restart();
                }
                else
                {
                    dict[key] = new InvChangeInfo(amount, Stopwatch.StartNew());
                }
            }
        }

        public bool HorizontalMovementStarted()
        {
            if (gameVersion == GameVersion.Feb2019)
            {
                bool currentInput = IsFeb2019HorizontalInputHeld();
                if (!feb2019HorizontalInputInitialized)
                {
                    feb2019HorizontalInputInitialized = true;
                    feb2019HorizontalInputOld = currentInput;
                    return false;
                }

                bool started = currentInput && !feb2019HorizontalInputOld;
                feb2019HorizontalInputOld = currentInput;
                return started;
            }

            if (MoveDirection == null)
                return false;

            MovementVector current = MoveDirection.New;
            MovementVector previous = MoveDirection.Old;
            return (current.Z != 0f && previous.Z == 0f)
                || (current.X != 0f && previous.X == 0f);
        }

        private bool IsFeb2019HorizontalInputHeld()
        {
            if (feb2019InputStates == null || feb2019ButtonBindings == null
                || feb2019ScanningInput == null || feb2019ClearInput == null
                || feb2019ScanningInput.New || feb2019ClearInput.New)
                return false;

            IntPtr inputStates = feb2019InputStates.New;
            IntPtr buttonBindings = feb2019ButtonBindings.New;
            if (inputStates == IntPtr.Zero || buttonBindings == IntPtr.Zero)
                return false;

            // Array3<int>: sizeX, sizeY, sizeZ, padding, data. Mono arrays use
            // length at 0x18 and their first element at 0x20 in this 64-bit build.
            int deviceCount = game.Read<int>(buttonBindings + 0x10);
            int buttonCount = game.Read<int>(buttonBindings + 0x14);
            int bindingSetCount = game.Read<int>(buttonBindings + 0x18);
            IntPtr bindingArray = game.Read<IntPtr>(buttonBindings + 0x20);
            if (deviceCount <= 0 || deviceCount > 8
                || buttonCount <= feb2019MoveRightButton || buttonCount > 256
                || bindingSetCount <= 0 || bindingSetCount > 8
                || bindingArray == IntPtr.Zero)
                return false;

            int bindingArrayLength = game.Read<int>(bindingArray + 0x18);
            int inputStateCount = game.Read<int>(inputStates + 0x18);
            if (bindingArrayLength <= 0 || inputStateCount <= 0)
                return false;

            IntPtr bindings = bindingArray + 0x20;
            IntPtr states = inputStates + 0x20;
            int deviceStride = buttonCount * bindingSetCount;

            for (int button = feb2019MoveForwardButton; button <= feb2019MoveRightButton; button++)
            {
                for (int device = 0; device < deviceCount; device++)
                {
                    for (int bindingSet = 0; bindingSet < bindingSetCount; bindingSet++)
                    {
                        int bindingIndex = device * deviceStride + button * bindingSetCount + bindingSet;
                        if (bindingIndex < 0 || bindingIndex >= bindingArrayLength)
                            continue;

                        int inputIndex = game.Read<int>(bindings + bindingIndex * sizeof(int));
                        if (inputIndex < 0 || inputIndex >= inputStateCount)
                            continue;

                        uint flags = game.Read<uint>(states + inputIndex * feb2019InputStateSize);
                        if ((flags & feb2019InputHeldFlag) != 0)
                            return true;
                    }
                }
            }

            return false;
        }

        public bool PlayerMovedHorizontally(float threshold = 0.001f)
        {
            if (PlayerControllerVelocity == null)
                return false;

            // GroundMotor writes this after CharacterController.Move and derives it
            // from the player's actual before/after world position.
            MovementVector movement = PlayerControllerVelocity.New;
            return movement.X * movement.X + movement.Z * movement.Z > threshold * threshold;
        }

        public bool PlayerJumped()
        {
            return IsPlayerJumping != null
                && IsPlayerJumping.Changed
                && IsPlayerJumping.New;
        }

        public bool PDAOpenedOrClosed()
        {
            if (PDAIsInUse != null)
                return PDAIsInUse.Changed;

            return gameVersion == GameVersion.Feb2019
                && PDASelected != null
                && PDAUI != null
                && PDAUI.New != IntPtr.Zero
                && PDAUI.Old != IntPtr.Zero
                && PDASelected.Changed;
        }

        public bool PDAClosed()
        {
            if (PDAIsInUse != null)
            {
                return PDAIsInUse.Changed
                    && !PDAIsInUse.New
                    && PDAIsInUse.Old;
            }

            return gameVersion == GameVersion.Feb2019
                && PDASelected != null
                && PDASelected.Changed
                && !PDASelected.New
                && PDASelected.Old;
        }

        public bool IsPDAClosed()
        {
            if (PDAIsInUse != null)
                return !PDAIsInUse.New;

            return gameVersion == GameVersion.Feb2019
                && (PDASelected == null || !PDASelected.New);
        }

        public bool February2019SurvivalStartArmTriggered()
        {
            return gameVersion == GameVersion.Feb2019
                && PDATab != null
                && PDATab.Changed
                && PDATab.Old == (int)global::LiveSplit.BelowZero.PDATab.Alarm
                && PDATab.New == (int)global::LiveSplit.BelowZero.PDATab.Inventory
                && !(IsLoadingScreenShowing?.New ?? true)
                && (PlayerControllerInputEnabled?.New ?? false);
        }

        public bool IntroCinematicEnded()
        {
            return IsIntroCinematicActive != null
                && IsIntroCinematicActive.Changed
                && IsIntroCinematicActive.Old
                && !IsIntroCinematicActive.New;
        }

        public bool IsGameplayReadyForInputStart()
        {
            if (isInMainMenu || wasInMainMenu
                || PlayerMain == null
                || !IsLiveManagedUnityObject(PlayerMain.New)
                || (IsLoadingScreenShowing?.New ?? true)
                || (IsIntroCinematicActive?.New ?? true)
                || !(PlayerControllerInputEnabled?.New ?? false))
                return false;

            string biome = BiomeString?.New;
            return !string.IsNullOrWhiteSpace(biome)
                && !string.Equals(biome, "None", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(biome, "MainMenu", StringComparison.OrdinalIgnoreCase);
        }

        public bool IsApplicationQuitting => ApplicationIsQuitting?.New ?? false;

        public bool BuilderMenuOpened()
        {
            if (BuilderMenuState == null || !BuilderMenuState.Changed || !BuilderMenuState.New)
                return false;

            return string.Equals(ActiveToolName.New, TechType.Builder.ToString(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(ActiveToolName.Old, TechType.Builder.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        public bool CraftingMenuOpened()
        {
            return CraftingMenu != null
                && CraftingMenu.New != IntPtr.Zero
                && CraftingMenu.Old == IntPtr.Zero;
        }

        public bool PickedUpSnowball()
        {
            return currentInventoryChanges.TryGetValue(TechType.SnowBall, out int delta) && delta > 0;
        }

        private bool PlayerHasItem(TechType techType) => PlayerInventory.ContainsKey(techType) || PlayerEquipment.Contains(techType);

        private bool PlayerHasItems(params TechType[] techTypes)
        {
            return techTypes != null
                && techTypes.Length > 0
                && techTypes.All(PlayerHasItem);
        }

        private int GetPlayerItemCount(TechType techType) => PlayerInventory.GetCount(techType) + PlayerEquipment.Count(item => item == techType);

        private int GetPlayerItemCountOld(TechType techType) => PlayerInventoryOld.GetCount(techType) + PlayerEquipmentOld.Count(item => item == techType);

        private bool IsPDAInventoryOpen()
        {
            bool pdaOpen = gameVersion == GameVersion.Feb2019
                ? (PDASelected?.New ?? false)
                : (PDAIsInUse?.New ?? false);
            if (!pdaOpen)
                return false;

            return (global::LiveSplit.BelowZero.PDATab)PDATab.New == global::LiveSplit.BelowZero.PDATab.Inventory;
        }

        private void UpdateStoryGoals()
        {
            newlyCompletedStoryGoals.Clear();
            if (isInMainMenu)
                return;

            if (!TryReadCompletedStoryGoals(out HashSet<string> currentGoals, out string failureReason))
            {
                LogStoryGoalReaderStatus($"Story goal reader waiting: {failureReason}");
                return;
            }

            if (!storyGoalsInitialized)
            {
                completedStoryGoals.Clear();
                completedStoryGoals.UnionWith(currentGoals);
                storyGoalsInitialized = true;
                LogStoryGoalReaderStatus($"Story goal tracking initialized with {currentGoals.Count} completed goals.");
                return;
            }

            LogStoryGoalReaderStatus("Story goal reader active.");

            foreach (string goal in currentGoals)
            {
                if (completedStoryGoals.Contains(goal))
                    continue;

                newlyCompletedStoryGoals.Add(goal);
                logger.Log($"Story goal completed: {goal}");
            }

            completedStoryGoals.Clear();
            completedStoryGoals.UnionWith(currentGoals);
        }

        private void LogStoryGoalReaderStatus(string status)
        {
            if (string.Equals(storyGoalReaderStatus, status, StringComparison.Ordinal))
                return;

            storyGoalReaderStatus = status;
            logger.Log(status);
        }

        private bool CompletedStoryGoal(StoryGoal goal)
        {
            return goal != StoryGoal.None
                && newlyCompletedStoryGoals.Contains(goal.ToString());
        }

        private bool HasCompletedStoryGoal(StoryGoal goal)
        {
            return storyGoalsInitialized
                && goal != StoryGoal.None
                && completedStoryGoals.Contains(goal.ToString());
        }

        private bool EarnedAchievement(Achievement achievement)
        {
            return achievement != Achievement.None
                && newlyCompletedStoryGoals.Contains(achievement.ToString());
        }

        private bool HasEarnedAchievement(Achievement achievement)
        {
            return storyGoalsInitialized
                && achievement != Achievement.None
                && completedStoryGoals.Contains(achievement.ToString());
        }

        public bool IntroCompleted()
        {
            return CompletedStoryGoal(StoryGoal.IntroComplete);
        }

        private bool HasNotCompletedStoryGoal(StoryGoal goal)
        {
            return storyGoalsInitialized
                && goal != StoryGoal.None
                && !completedStoryGoals.Contains(goal.ToString());
        }

        private bool IsBraceSplitTriggered()
        {
            if (CompletedStoryGoal(StoryGoal.EndGameEnterShip))
            {
                braceInteractionWindow.Restart();
                braceReadyForCinematic = false;
                logger.Log("Brace watch armed from EndGameEnterShip.");
                return false;
            }

            if (!braceInteractionWindow.IsRunning)
                return false;

            if (braceInteractionWindow.ElapsedMilliseconds > maxBraceInteractionWindowMs)
            {
                braceInteractionWindow.Reset();
                braceReadyForCinematic = false;
                logger.Log("Brace watch expired before cinematic started.");
                return false;
            }

            if (!braceReadyForCinematic)
            {
                if (IsBraceReadyForNextCinematic())
                {
                    braceReadyForCinematic = true;
                    logger.Log("Brace watch ready; waiting for next cinematic.");
                }

                return false;
            }

            if (!BraceCinematicStarted())
                return false;

            braceInteractionWindow.Reset();
            braceReadyForCinematic = false;
            logger.Log("Brace split: endgame cinematic started after EndGameEnterShip.");
            return true;
        }

        private bool PlayerDied()
        {
            return (Health.New <= 0 && Health.Old > 0)
                || (DeathScreenActive.New && !DeathScreenActive.Old);
        }

        private bool IsAnimationPlaying()
        {
            return AnimationPlaying != null
                && AnimationPlaying.Changed
                && AnimationPlaying.New
                && !AnimationPlaying.Old;
        }

        private bool IsAnimationEnding()
        {
            return AnimationPlaying != null
                && AnimationPlaying.Changed
                && !AnimationPlaying.New
                && AnimationPlaying.Old;
        }

        private bool IsInventoryFull()
        {
            return playerInventorySlotsUsed == inventoryCapacitySlots
                && playerInventorySlotsUsedOld != inventoryCapacitySlots;
        }

        private bool IsInsideBiome(Biome biome)
        {
            return BiomeMatches(BiomeString.New, biome);
        }

        private bool IsInsideBiomes(params Biome[] biomes)
        {
            return biomes != null && biomes.Any(IsInsideBiome);
        }

        private bool WasInsideBiome(Biome biome)
        {
            return BiomeMatches(BiomeString.Old, biome);
        }

        private bool TransitionedFromBiome(Biome sourceBiome)
        {
            return BiomeString.Changed
                && WasInsideBiome(sourceBiome)
                && !IsInsideBiome(sourceBiome)
                && !isInMainMenu
                && !string.IsNullOrWhiteSpace(BiomeString.New)
                && !string.Equals(BiomeString.New, "None", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(BiomeString.New, "MainMenu", StringComparison.OrdinalIgnoreCase);
        }

        private bool TransitionedBetweenBiomes(Biome sourceBiome, Biome destinationBiome)
        {
            return BiomeString.Changed
                && WasInsideBiome(sourceBiome)
                && IsInsideBiome(destinationBiome);
        }

        private bool IsWithinBounds(float[] bounds, bool old = false)
        {
            if (bounds == null || bounds.Length < 6)
                return false;

            bool hasManagedPosition = PlayerLastPositionX != null
                && PlayerLastPositionY != null
                && PlayerLastPositionZ != null;

            Pointer<float> positionX = hasManagedPosition ? PlayerLastPositionX : DirectPositionX;
            Pointer<float> positionY = hasManagedPosition ? PlayerLastPositionY : DirectPositionY;
            Pointer<float> positionZ = hasManagedPosition ? PlayerLastPositionZ : DirectPositionZ;
            if (positionX == null || positionY == null || positionZ == null)
                return false;

            float x = old ? positionX.Old : positionX.New;
            float y = old ? positionY.Old : positionY.New;
            float z = old ? positionZ.Old : positionZ.New;
            if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z))
                return false;

            return x >= Math.Min(bounds[0], bounds[1]) && x <= Math.Max(bounds[0], bounds[1])
                && y >= Math.Min(bounds[2], bounds[3]) && y <= Math.Max(bounds[2], bounds[3])
                && z >= Math.Min(bounds[4], bounds[5]) && z <= Math.Max(bounds[4], bounds[5]);
        }

        private static bool BiomeMatches(string currentBiome, Biome expectedBiome)
        {
            return expectedBiome != Biome.None
                && expectedBiome != Biome.Any
                && string.Equals(currentBiome, expectedBiome.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        private bool KnowsTech(params TechType[] techTypes)
        {
            return techTypes != null
                && techTypes.Any(techType => techType != TechType.None && KnownTech.Contains(techType));
        }

        private bool UnlockedTech(params TechType[] techTypes)
        {
            return techTypes != null
                && techTypes.Any(techType => techType != TechType.None
                    && KnownTech.Contains(techType)
                    && !KnownTechOld.Contains(techType));
        }

        private bool InventoryItemRemovedOutsidePDA(TechType techType)
        {
            bool itemDropped = currentInventoryChanges.TryGetValue(techType, out int delta) && delta < 0;
            if (!itemDropped)
                return false;

            string displayName = Localization.GetDisplayName(techType);

            if (IsPDAInventoryOpen())
            {
                logger.Log($"Ignored {displayName} inventory removal while PDA inventory was open.");
                return false;
            }

            logger.Log($"{displayName} removed from inventory outside PDA inventory.");
            if (lastThrowSplitTool == techType && throwSplitCooldown.ElapsedMilliseconds <= minThrowSplitCooldownMs)
                return false;

            lastThrowSplitTool = techType;
            throwSplitCooldown.Restart();
            return true;
        }

        private void UpdateEncyclopedia()
        {
            if (!TryReadPDAEncyclopedia(out List<EncyclopediaEntry> currentEncyclopedia))
                return;

            if (!encyclopediaInitialized)
            {
                Encyclopedia = currentEncyclopedia;
                EncyclopediaOld = new List<EncyclopediaEntry>(currentEncyclopedia);
                encyclopediaInitialized = true;
                logger.Log($"Encyclopedia reader initialized ({Encyclopedia.Count} entries).");
                return;
            }

            EncyclopediaOld = Encyclopedia;
            Encyclopedia = currentEncyclopedia;
        }

        private void UpdateCraftAndBuildState()
        {
            startedCraft = TechType.None;
            fallbackCompletedCraft = TechType.None;
            completedBuild = TechType.None;

            if (CraftedNode != null && CraftedNode.Changed && CraftedNode.New != 0)
                RecordStartedCraft((TechType)CraftedNode.New, "Craft");

            UpdateHoverpadCraftState();
            UpdateCraftAnalyticsState();
            UpdatePendingBuilderCompletion();
        }

        private void UpdateHoverpadCraftState()
        {
            IntPtr hoverpadConstructorPtr = trackedHoverpadConstructorPtr;
            if (hoverpadConstructorPtr == IntPtr.Zero || off_hoverpadConstructorConstructing == 0)
                return;

            if (!IsLiveManagedUnityObject(hoverpadConstructorPtr))
            {
                trackedHoverpadConstructorPtr = IntPtr.Zero;
                return;
            }

            bool isConstructing = game.Read<bool>(hoverpadConstructorPtr + off_hoverpadConstructorConstructing);
            if (!hoverpadConstructingInitialized)
            {
                hoverpadConstructingOld = isConstructing;
                hoverpadConstructingInitialized = true;
                return;
            }

            if (!hoverpadConstructingOld && isConstructing)
                RecordStartedCraft(TechType.Hoverbike, "Craft");

            hoverpadConstructingOld = isConstructing;
        }

        private void UpdatePendingBuilderCompletion()
        {
            if (BuilderMenuState != null && BuilderMenuState.Changed && BuilderMenuState.Old && !BuilderMenuState.New)
            {
                builderMenuSelectionPending = true;
                builderMenuSelectionWindow.Restart();
            }

            if (builderMenuSelectionPending && builderMenuSelectionWindow.ElapsedMilliseconds > maxBuilderMenuSelectionWindowMs)
            {
                builderMenuSelectionPending = false;
                builderMenuSelectionWindow.Reset();
            }

            if (builderMenuSelectionPending
                && BuilderPrefab != null
                && BuilderPrefab.Changed
                && BuilderPrefab.Old == IntPtr.Zero
                && BuilderPrefab.New != IntPtr.Zero
                && BuilderLastTechType != null
                && (TechType)BuilderLastTechType.New != TechType.None)
            {
                pendingBuilderCompletionTechType = (TechType)BuilderLastTechType.New;
                logger.Log($"Build armed: {pendingBuilderCompletionTechType}");
                builderMenuSelectionPending = false;
                builderMenuSelectionWindow.Reset();
                return;
            }

            if (pendingBuilderCompletionTechType == TechType.None
                || BuilderPrefab == null
                || BuilderLastTechType == null)
                return;

            bool builderMenuClosed = BuilderMenuState != null
                && BuilderMenuState.Changed
                && BuilderMenuState.Old
                && !BuilderMenuState.New;

            if (BuilderPrefab.Changed
                && BuilderPrefab.Old == IntPtr.Zero
                && BuilderPrefab.New != IntPtr.Zero
                && !builderMenuClosed
                && (TechType)BuilderLastTechType.New == pendingBuilderCompletionTechType)
            {
                completedBuild = pendingBuilderCompletionTechType;
                logger.Log($"Build completed: {completedBuild}");
                pendingBuilderCompletionTechType = TechType.None;
            }
        }

        private void RecordStartedCraft(TechType techType, string source)
        {
            if (techType == TechType.None)
                return;

            startedCraft = techType;
            suppressCraftCompletionFallback.Add(techType);
            logger.Log($"{source} started: {startedCraft}");
        }

        private bool TryConsumeStartedCraft(TechType techType)
        {
            if (startedCraft != techType)
                return false;

            startedCraft = TechType.None;
            return true;
        }

        private bool TryConsumeCompletedCraftFallback(TechType techType)
        {
            if (fallbackCompletedCraft != techType)
                return false;

            fallbackCompletedCraft = TechType.None;
            return true;
        }

        private bool TryConsumeCompletedBuild(TechType techType)
        {
            if (completedBuild != techType)
                return false;

            completedBuild = TechType.None;
            return true;
        }

        private void CaptureHoverpadConstructor()
        {
            IntPtr activeTarget = GuiHandActiveTarget?.New ?? IntPtr.Zero;
            if (activeTarget != IntPtr.Zero
                && TryGetManagedObjectTypeName(activeTarget, out string typeName)
                && !string.IsNullOrEmpty(typeName))
            {
                switch (typeName)
                {
                    case "HoverpadConstructor":
                        trackedHoverpadConstructorPtr = activeTarget;
                        break;

                    case "GUI_HoverpadTerminal":
                        trackedHoverpadConstructorPtr = ResolveHoverpadConstructorFromHoverpad(
                            ReadObjectFieldPointer(activeTarget, off_hoverpadTerminalHoverpad));
                        break;

                    case "Hoverpad":
                        trackedHoverpadConstructorPtr = ResolveHoverpadConstructorFromHoverpad(activeTarget);
                        break;
                }
            }
        }

        private IntPtr ResolveHoverpadConstructorFromHoverpad(IntPtr hoverpadPtr)
        {
            if (hoverpadPtr == IntPtr.Zero)
                return IntPtr.Zero;

            IntPtr constructorPtr = ReadObjectFieldPointer(hoverpadPtr, off_hoverpadConstructorField);
            return IsLiveManagedUnityObject(constructorPtr) ? constructorPtr : IntPtr.Zero;
        }

        private IntPtr ReadObjectFieldPointer(IntPtr objectPtr, int offset)
        {
            if (objectPtr == IntPtr.Zero || offset == 0)
                return IntPtr.Zero;

            return game.Read<IntPtr>(objectPtr + offset);
        }

        private bool BraceCinematicStarted()
        {
            if (!braceInteractionWindow.IsRunning)
                return false;

            if (isInMainMenu || wasInMainMenu)
                return false;

            if (IsLoadingScreenShowing != null && IsLoadingScreenShowing.Changed)
            {
                if (IsLoadingScreenShowing.New && !IsLoadingScreenShowing.Old)
                    return true;
            }

            if (IsAnimationPlaying())
                return true;

            if (PlayerControllerInputEnabled != null && PlayerControllerInputEnabled.Changed)
            {
                if (!PlayerControllerInputEnabled.New && PlayerControllerInputEnabled.Old)
                    return true;
            }

            return false;
        }

        private bool IsBraceReadyForNextCinematic()
        {
            if (!braceInteractionWindow.IsRunning || isInMainMenu || wasInMainMenu)
                return false;

            if (IsLoadingScreenShowing?.New ?? false)
                return false;

            if (AnimationPlaying?.New ?? false)
                return false;

            if (PlayerControllerInputEnabled != null && !PlayerControllerInputEnabled.New)
                return false;

            return true;
        }

        private bool TryGetManagedObjectTypeName(IntPtr objectPtr, out string typeName)
        {
            typeName = null;
            if (objectPtr == IntPtr.Zero)
                return false;

            IntPtr vtablePtr = game.Read<IntPtr>(objectPtr);
            if (vtablePtr == IntPtr.Zero)
                return false;

            IntPtr klassPtr = game.Read<IntPtr>(vtablePtr);
            if (klassPtr == IntPtr.Zero)
                return false;

            string className = mono.GetClassName(klassPtr);
            if (string.IsNullOrEmpty(className))
                return false;

            typeName = className;
            return true;
        }

        private void UpdateCraftAnalyticsState()
        {
            Dictionary<TechType, int> currentCounts = ReadCraftCountTotals();
            if (!craftAnalyticsInitialized)
            {
                craftCounts.Clear();
                foreach (KeyValuePair<TechType, int> pair in currentCounts)
                    craftCounts[pair.Key] = pair.Value;

                craftAnalyticsInitialized = true;
                return;
            }

            foreach (KeyValuePair<TechType, int> pair in currentCounts)
            {
                int oldCount = craftCounts.TryGetValue(pair.Key, out int previousCount) ? previousCount : 0;
                if (pair.Value <= oldCount)
                    continue;

                if (suppressCraftCompletionFallback.Remove(pair.Key))
                {
                    logger.Log($"Craft completion observed after start: {pair.Key}");
                    continue;
                }

                if (fallbackCompletedCraft == TechType.None)
                {
                    fallbackCompletedCraft = pair.Key;
                    logger.Log($"Craft completion fallback observed: {pair.Key}");
                }
            }

            craftCounts.Clear();
            foreach (KeyValuePair<TechType, int> pair in currentCounts)
                craftCounts[pair.Key] = pair.Value;
        }

        private void TryInitializeCraftedNode()
        {
            if (CraftedNode != null
                || craftedNodePtr == null
                || mono == null
                || gameVersion == GameVersion.Feb2019)
                return;

            var unity = (UnityHelperTask.UnityHelperBase)mono;
            IntPtr nodeKlass = unity.TryFindClassOnce("uGUI_CraftingMenu+Node", mono.MainImage);
            if (nodeKlass == IntPtr.Zero)
                return;

            int off_nodeTechType = mono.GetFieldOffset(nodeKlass, "techType");
            CraftedNode = new MonoNestedPointerFactory(game, mono).Make<int>(craftedNodePtr, off_nodeTechType);
            logger.Log($"Modern crafted node techType offset resolved at 0x{off_nodeTechType:X}.");
        }

        private void UpdateItemExchangerLaunchState()
        {
            if (!TryReadItemExchangerLaunching(
                out bool isLaunching,
                out int rocketCount,
                out string status))
            {
                LogSampleLaunchReaderStatus(status);
                return;
            }

            LogSampleLaunchReaderStatus(rocketCount == 0
                ? "February 2019 sample launch reader active; waiting for an exchanger rocket."
                : $"February 2019 sample launch reader tracking {rocketCount} exchanger rocket(s).");

            if (!itemExchangerLaunchInitialized)
            {
                itemExchangerLaunchInitialized = true;
                itemExchangerLaunchingOld = isLaunching;
                if (isLaunching)
                    TriggerSampleLaunch();
                return;
            }

            if (isLaunching && !itemExchangerLaunchingOld)
                TriggerSampleLaunch();

            itemExchangerLaunchingOld = isLaunching;
        }

        private void TriggerSampleLaunch()
        {
            if (!HasCompletedStoryGoal(StoryGoal.Log_BioscannerFirstUse)
                || !HasNotCompletedStoryGoal(StoryGoal.Log_Vesper_9))
                return;

            sampleLaunchTriggered = true;
            logger.Log("February 2019 Send Sample launch button activated.");
        }

        private bool TryReadItemExchangerLaunching(
            out bool isLaunching,
            out int rocketCount,
            out string status)
        {
            isLaunching = false;
            rocketCount = 0;
            status = string.Empty;

            if (gameVersion != GameVersion.Feb2019
                || itemExchangerRocketsPtr == null
                || itemExchangerKlass == IntPtr.Zero
                || off_itemExchangerIsLaunching == 0)
            {
                status = "February 2019 sample launch reader is unavailable.";
                return false;
            }

            IntPtr rockets = itemExchangerRocketsPtr.New;
            if (rockets == IntPtr.Zero)
            {
                status = "February 2019 sample launch reader waiting for ItemExchangerManager.";
                return false;
            }

            IntPtr slots = game.Read<IntPtr>(rockets + legacyHashSetSlotsOffset);
            if (slots == IntPtr.Zero)
            {
                status = "February 2019 sample launch reader active; waiting for an exchanger rocket.";
                return true;
            }

            int length = game.Read<int>(slots + arr_off_len);
            if (length < 0 || length > 4096)
            {
                status = "February 2019 sample launch reader found an invalid rocket collection.";
                return false;
            }

            IntPtr values = slots + arr_data_base;
            for (int i = 0; i < length; i++)
            {
                IntPtr exchanger = game.Read<IntPtr>(values + i * game.PointerSize);
                if (!IsItemExchangerObject(exchanger))
                    continue;

                rocketCount++;
                if (game.Read<bool>(exchanger + off_itemExchangerIsLaunching))
                    isLaunching = true;
            }

            return true;
        }

        private bool IsItemExchangerObject(IntPtr exchanger)
        {
            if (exchanger == IntPtr.Zero || itemExchangerKlass == IntPtr.Zero)
                return false;

            // A Mono object begins with its MonoVTable pointer, and the first
            // MonoVTable field is the exact MonoClass pointer. Checking that
            // identity prevents unrelated Unity objects from being mistaken
            // for ItemExchanger instances while scanning the generic HashSet.
            IntPtr vtable = game.Read<IntPtr>(exchanger);
            if (vtable == IntPtr.Zero)
                return false;

            IntPtr klass = game.Read<IntPtr>(vtable);
            return klass == itemExchangerKlass && IsLiveManagedUnityObject(exchanger);
        }

        private void LogSampleLaunchReaderStatus(string status)
        {
            if (string.IsNullOrEmpty(status)
                || string.Equals(sampleLaunchReaderStatus, status, StringComparison.Ordinal))
                return;

            sampleLaunchReaderStatus = status;
            logger.Log(status);
        }

        private bool TryConsumeSampleLaunch()
        {
            if (!sampleLaunchTriggered)
                return false;

            sampleLaunchTriggered = false;
            return true;
        }

        public void ResetRunState()
        {
            startedTimerBefore = false;
            inventoryInitialized = false;
            blueprintsInitialized = false;
            encyclopediaInitialized = false;
            currentInventoryChanges.Clear();
            curPickUpCounts.Clear();
            curDropCounts.Clear();
            playerInventorySlotsUsed = 0;
            playerInventorySlotsUsedOld = 0;
            PlayerInventory.Clear();
            PlayerInventoryOld.Clear();
            PlayerEquipment.Clear();
            PlayerEquipmentOld.Clear();
            KnownTech.Clear();
            KnownTechOld.Clear();
            Encyclopedia.Clear();
            EncyclopediaOld.Clear();
            throwSplitCooldown.Reset();
            lastThrowSplitTool = TechType.None;
            startedCraft = TechType.None;
            fallbackCompletedCraft = TechType.None;
            completedBuild = TechType.None;
            craftAnalyticsInitialized = false;
            craftCounts.Clear();
            suppressCraftCompletionFallback.Clear();
            storyGoalsInitialized = false;
            completedStoryGoals.Clear();
            newlyCompletedStoryGoals.Clear();
            pendingBuilderCompletionTechType = TechType.None;
            builderMenuSelectionPending = false;
            builderMenuSelectionWindow.Reset();
            braceInteractionWindow.Reset();
            braceReadyForCinematic = false;
            trackedHoverpadConstructorPtr = IntPtr.Zero;
            hoverpadConstructingInitialized = false;
            hoverpadConstructingOld = false;
            feb2019HorizontalInputInitialized = false;
            feb2019HorizontalInputOld = false;
            itemExchangerLaunchInitialized = false;
            itemExchangerLaunchingOld = false;
            sampleLaunchTriggered = false;
            sampleLaunchReaderStatus = string.Empty;
        }

        private void InitializeVersionSpecificSignalPointers()
        {
            if (gameVersion != GameVersion.Feb2019)
            {
                try
                {
                    Pointer<bool> animationPointer = MakeModulePointer<bool>("mono-2.0-bdwgc.dll", 0x499C78, 0x40, 0xF0, 0x28, 0x260, 0xA8);
                    if (animationPointer != null)
                    {
                        AnimationPlaying = animationPointer;
                        logger.Log("Using direct Below Zero animation pointer.");
                    }
                }
                catch (Exception ex)
                {
                    logger.Log($"Direct animation pointer unavailable: {ex.Message}");
                }

                try
                {
                    Pointer<bool> introPointer = MakeModulePointer<bool>("fmodstudio.dll", 0x2CED70, 0x28, 0x18, 0x190, 0x448, 0x20, 0xB0, 0x28)
                        ?? MakeModulePointer<bool>("fmodstudiol.dll", 0x2CED70, 0x28, 0x18, 0x190, 0x448, 0x20, 0xB0, 0x28);
                    if (introPointer != null)
                    {
                        IsIntroCinematicActive = introPointer;
                        logger.Log("Using direct Below Zero intro cinematic pointer.");
                    }
                }
                catch (Exception ex)
                {
                    logger.Log($"Direct intro cinematic pointer unavailable: {ex.Message}");
                }
            }
            else
            {
                logger.Log("Skipping newer-version direct pointers for February 2019.");
            }

            try
            {
                switch (gameVersion)
                {
                    case GameVersion.Aug2021:
                        DirectPositionX = MakeModulePointer<float>("UnityPlayer.dll", 0x17B84D8, 0x150, 0xBF8);
                        DirectPositionY = MakeModulePointer<float>("UnityPlayer.dll", 0x17B84D8, 0x150, 0xBFC);
                        DirectPositionZ = MakeModulePointer<float>("UnityPlayer.dll", 0x17B84D8, 0x150, 0xC00);
                        if (DirectPositionX != null && DirectPositionY != null && DirectPositionZ != null)
                            logger.Log("Using Aug2021 direct position pointers.");
                        break;

                    case GameVersion.Oct2025:
                        DirectPositionX = MakeModulePointer<float>("fmodstudio.dll", 0x2CED70, 0xE0, 0x8, 0x20, 0x48C)
                            ?? MakeModulePointer<float>("fmodstudiol.dll", 0x2CED70, 0xE0, 0x8, 0x20, 0x48C);
                        DirectPositionY = MakeModulePointer<float>("fmodstudio.dll", 0x2CED70, 0xE0, 0x8, 0x20, 0x490)
                            ?? MakeModulePointer<float>("fmodstudiol.dll", 0x2CED70, 0xE0, 0x8, 0x20, 0x490);
                        DirectPositionZ = MakeModulePointer<float>("fmodstudio.dll", 0x2CED70, 0xE0, 0x8, 0x20, 0x494)
                            ?? MakeModulePointer<float>("fmodstudiol.dll", 0x2CED70, 0xE0, 0x8, 0x20, 0x494);
                        if (DirectPositionX != null && DirectPositionY != null && DirectPositionZ != null)
                            logger.Log("Using Oct2025 direct position pointers.");
                        break;
                }
            }
            catch (Exception ex)
            {
                logger.Log($"Direct position pointers unavailable: {ex.Message}");
            }
        }

        private Pointer<T> MakeModulePointer<T>(string moduleName, int moduleOffset, params int[] offsets) where T : unmanaged
        {
            ProcessModule module = game?.Process.Modules()
                .FirstOrDefault(m =>
                    string.Equals(m.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(m.FileName), moduleName, StringComparison.OrdinalIgnoreCase));

            if (module == null)
                return null;

            var factory = new NestedPointerFactory(game);
            return factory.Make<T>(module.BaseAddress + moduleOffset, offsets);
        }

        // These fields are populated directly by the process-memory reader.
#pragma warning disable CS0649
        private struct MovementVector
        {
            public float X;
            public float Y;
            public float Z;
        }
#pragma warning restore CS0649

        private void ResolveUnityObjectCachedPtrOffset(UnityHelperTask.UnityHelperBase unity)
        {
            unityObjectCachedPtrOffset = 0x10;

            try
            {
                IntPtr unityCoreImage = unity.TryFindImageOnce(
                    "UnityEngine.CoreModule",
                    "UnityEngine.CoreModule.dll",
                    "UnityEngine",
                    "UnityEngine.dll");

                if (unityCoreImage == IntPtr.Zero)
                {
                    logger.Log("Unity core image not found; using fallback UnityEngine.Object.m_CachedPtr offset 0x10.");
                    return;
                }

                IntPtr objectKlass = unity.TryFindClassOnce("Object", unityCoreImage);
                if (objectKlass == IntPtr.Zero)
                {
                    logger.Log("UnityEngine.Object class not found; using fallback UnityEngine.Object.m_CachedPtr offset 0x10.");
                    return;
                }

                int cachedPtrOffset = mono.GetFieldOffset(objectKlass, "m_CachedPtr");
                if (cachedPtrOffset != 0)
                {
                    unityObjectCachedPtrOffset = cachedPtrOffset;
                    logger.Log($"UnityEngine.Object.m_CachedPtr resolved at 0x{unityObjectCachedPtrOffset:X}.");
                    return;
                }
            }
            catch (Exception ex)
            {
                logger.Log($"Failed to resolve UnityEngine.Object.m_CachedPtr, using fallback 0x10: {ex.Message}");
                return;
            }

            logger.Log("Using fallback UnityEngine.Object.m_CachedPtr offset 0x10.");
        }

        private bool IsLiveManagedUnityObject(IntPtr rawObject)
        {
            if (rawObject == IntPtr.Zero)
                return false;

            return game.Read<IntPtr>(rawObject + unityObjectCachedPtrOffset) != IntPtr.Zero;
        }

        private static bool IsMainMenuPosition(float x, float y, float z)
        {
            if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z))
                return false;

            return Math.Abs(x) <= 0.01f
                && Math.Abs(y - 1.75f) <= 0.01f
                && Math.Abs(z) <= 0.01f;
        }

        private List<TechType> ReadEquipmentTypes()
        {
            var result = new List<TechType>();

            IntPtr invMain = game.Read<IntPtr>(mono.GetStaticAddress(invStaticKlass) + invStaticOffset);
            if (invMain == IntPtr.Zero)
                return result;

            IntPtr equipment = game.Read<IntPtr>(invMain + off_equipment);
            if (equipment == IntPtr.Zero)
                return result;

            IntPtr dict = game.Read<IntPtr>(equipment + off_equippedCount);
            if (dict == IntPtr.Zero)
                return result;

            if (gameVersion == GameVersion.Feb2019)
                return ReadLegacyEquipmentTypes(dict);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int versionBefore = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : 0;

                IntPtr entriesArr = game.Read<IntPtr>(dict + dict_off_entries);
                if (entriesArr == IntPtr.Zero)
                    break;

                int len = game.Read<int>(entriesArr + arr_off_len);
                if (len <= 0 || len > 200000)
                    break;

                IntPtr basePtr = entriesArr + arr_data_base;
                const int stride = 16;

                for (int i = 0; i < len; i++)
                {
                    IntPtr entry = basePtr + i * stride;
                    int hashCode = game.Read<int>(entry + 0x00);
                    if (hashCode < 0)
                        continue;

                    int keyInt = game.Read<int>(entry + 0x08);
                    int count = game.Read<int>(entry + 0x0C);
                    if (keyInt <= 0 || count <= 0)
                        continue;

                    for (int item = 0; item < count; item++)
                        result.Add((TechType)keyInt);
                }

                int versionAfter = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : versionBefore;
                if (versionAfter == versionBefore)
                    return result;

                result.Clear();
            }

            return result;
        }

        private void TryInitializeHoverpadOffsets()
        {
            if (off_hoverpadConstructorField != 0
                && off_hoverpadTerminalHoverpad != 0
                && off_hoverpadConstructorConstructing != 0)
                return;

            var unity = mono as UnityHelperTask.UnityHelperBase;
            if (unity == null)
                return;

            IntPtr hoverpadKlass = unity.TryFindClassOnce("Hoverpad", mono.MainImage);
            IntPtr terminalKlass = unity.TryFindClassOnce("GUI_HoverpadTerminal", mono.MainImage);
            IntPtr constructorKlass = unity.TryFindClassOnce("HoverpadConstructor", mono.MainImage);
            if (hoverpadKlass == IntPtr.Zero || terminalKlass == IntPtr.Zero || constructorKlass == IntPtr.Zero)
                return;

            int constructorField = unity.ResolveFieldOffsetByNameOrPredicate(
                hoverpadKlass,
                new[] { "constructor" },
                name => string.Equals(name, "constructor", StringComparison.Ordinal));
            int terminalHoverpad = unity.ResolveFieldOffsetByNameOrPredicate(
                terminalKlass,
                new[] { "hoverpad" },
                name => string.Equals(name, "hoverpad", StringComparison.Ordinal));
            int constructing = unity.ResolveFieldOffsetByNameOrPredicate(
                constructorKlass,
                new[] { "_constructing" },
                name => UnityHelperTask.UnityNameUtil.NameHas(name, "constructing"));
            if (constructorField == 0 || terminalHoverpad == 0 || constructing == 0)
                return;

            off_hoverpadConstructorField = constructorField;
            off_hoverpadTerminalHoverpad = terminalHoverpad;
            off_hoverpadConstructorConstructing = constructing;
            logger.Log("Hoverpad crafting metadata initialized.");
        }

        private List<TechType> ReadLegacyEquipmentTypes(IntPtr dict)
        {
            var result = new List<TechType>();

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int generationBefore = game.Read<int>(dict + legacyDictionaryGenerationOffset);
                if (!TryReadLegacyDictionaryArrays(dict, out IntPtr linksArray, out IntPtr keysArray, out IntPtr valuesArray, out int touched))
                    return result;

                IntPtr links = linksArray + arr_data_base;
                IntPtr keys = keysArray + arr_data_base;
                IntPtr values = valuesArray + arr_data_base;
                for (int i = 0; i < touched; i++)
                {
                    if (!IsLegacyCollectionSlotOccupied(links, i))
                        continue;

                    int keyInt = game.Read<int>(keys + i * sizeof(int));
                    int count = game.Read<int>(values + i * sizeof(int));
                    if (keyInt <= 0 || count <= 0)
                        continue;

                    for (int item = 0; item < count; item++)
                        result.Add((TechType)keyInt);
                }

                int generationAfter = game.Read<int>(dict + legacyDictionaryGenerationOffset);
                if (generationAfter == generationBefore)
                    return result;

                result.Clear();
            }

            return result;
        }

        private InventorySnapshot ReadInventorySnapshot()
        {
            var empty = new Dictionary<TechType, int>();

            IntPtr invMain = game.Read<IntPtr>(mono.GetStaticAddress(invStaticKlass) + invStaticOffset);
            if (invMain == IntPtr.Zero)
                return new InventorySnapshot(empty, 0, gameVersion != GameVersion.Feb2019);

            IntPtr container = game.Read<IntPtr>(invMain + off_container);
            if (container == IntPtr.Zero)
                return new InventorySnapshot(empty, 0, gameVersion != GameVersion.Feb2019);

            IntPtr dict = game.Read<IntPtr>(container + off_itemsDict);
            if (dict == IntPtr.Zero)
                return new InventorySnapshot(empty, 0, gameVersion != GameVersion.Feb2019);

            if (gameVersion == GameVersion.Feb2019)
                return ReadLegacyInventorySnapshot(dict);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                var result = new Dictionary<TechType, int>();
                int slotsUsed = 0;
                int versionBefore = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : 0;

                IntPtr entriesArr = game.Read<IntPtr>(dict + dict_off_entries);
                if (entriesArr == IntPtr.Zero)
                {
                    int versionAfterEmpty = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : versionBefore;
                    if (versionAfterEmpty == versionBefore)
                        return new InventorySnapshot(result, slotsUsed, true);

                    continue;
                }

                int len = game.Read<int>(entriesArr + arr_off_len);
                if (len == 0)
                {
                    int versionAfterEmpty = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : versionBefore;
                    if (versionAfterEmpty == versionBefore)
                        return new InventorySnapshot(result, slotsUsed, true);

                    continue;
                }

                if (len < 0 || len > 200000)
                    break;

                IntPtr basePtr = entriesArr + arr_data_base;
                const int stride = 24;

                for (int i = 0; i < len; i++)
                {
                    IntPtr entry = basePtr + i * stride;
                    int hashCode = game.Read<int>(entry + 0x00);
                    if (hashCode < 0)
                        continue;

                    int keyInt = game.Read<int>(entry + 0x08);
                    IntPtr itemGroupPtr = game.Read<IntPtr>(entry + 0x10);
                    if (keyInt <= 0 || itemGroupPtr == IntPtr.Zero)
                        continue;

                    int id = off_itemGroup_id != 0 ? game.Read<int>(itemGroupPtr + off_itemGroup_id) : keyInt;
                    if (id != keyInt)
                        continue;

                    IntPtr listPtr = game.Read<IntPtr>(itemGroupPtr + off_itemGroup_items);
                    if (listPtr == IntPtr.Zero)
                        continue;

                    int count = game.Read<int>(listPtr + off_list_size);
                    if ((uint)count > 100000)
                        continue;

                    int width = off_itemGroup_width != 0 ? game.Read<int>(itemGroupPtr + off_itemGroup_width) : 1;
                    int height = off_itemGroup_height != 0 ? game.Read<int>(itemGroupPtr + off_itemGroup_height) : 1;
                    if (width <= 0)
                        width = 1;
                    if (height <= 0)
                        height = 1;

                    result[(TechType)keyInt] = count;
                    slotsUsed += width * height * count;
                }

                int versionAfter = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : versionBefore;
                if (versionAfter == versionBefore)
                    return new InventorySnapshot(result, slotsUsed, true);
            }

            return new InventorySnapshot(empty, 0, true);
        }

        private InventorySnapshot ReadLegacyInventorySnapshot(IntPtr dict)
        {
            var empty = new Dictionary<TechType, int>();

            for (int attempt = 0; attempt < 3; attempt++)
            {
                var result = new Dictionary<TechType, int>();
                int slotsUsed = 0;
                int generationBefore = game.Read<int>(dict + legacyDictionaryGenerationOffset);
                if (!TryReadLegacyDictionaryArrays(dict, out IntPtr linksArray, out IntPtr keysArray, out IntPtr valuesArray, out int touched))
                    return new InventorySnapshot(empty, 0, false);

                IntPtr links = linksArray + arr_data_base;
                IntPtr keys = keysArray + arr_data_base;
                IntPtr values = valuesArray + arr_data_base;
                for (int i = 0; i < touched; i++)
                {
                    if (!IsLegacyCollectionSlotOccupied(links, i))
                        continue;

                    int keyInt = game.Read<int>(keys + i * sizeof(int));
                    IntPtr itemGroupPtr = game.Read<IntPtr>(values + i * game.PointerSize);
                    if (keyInt <= 0 || itemGroupPtr == IntPtr.Zero)
                        continue;

                    int id = game.Read<int>(itemGroupPtr + off_itemGroup_id);
                    if (id != keyInt)
                        continue;

                    IntPtr listPtr = game.Read<IntPtr>(itemGroupPtr + off_itemGroup_items);
                    if (listPtr == IntPtr.Zero)
                        continue;

                    int count = game.Read<int>(listPtr + off_list_size);
                    if ((uint)count > 100000)
                        continue;

                    int width = Math.Max(1, game.Read<int>(itemGroupPtr + off_itemGroup_width));
                    int height = Math.Max(1, game.Read<int>(itemGroupPtr + off_itemGroup_height));
                    result[(TechType)keyInt] = count;
                    slotsUsed += width * height * count;
                }

                int generationAfter = game.Read<int>(dict + legacyDictionaryGenerationOffset);
                if (generationAfter == generationBefore)
                    return new InventorySnapshot(result, slotsUsed, true);
            }

            return new InventorySnapshot(empty, 0, false);
        }

        private Dictionary<TechType, int> ReadCraftCountTotals()
        {
            var result = new Dictionary<TechType, int>();
            IntPtr dict = craftingAnalyticsEntriesPtr?.New ?? IntPtr.Zero;
            if (dict == IntPtr.Zero)
                return result;

            const int stride = 36;
            const int keyOffset = 0x08;
            const int craftCountOffset = 0x18;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int versionBefore = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : 0;

                IntPtr entriesArr = game.Read<IntPtr>(dict + dict_off_entries);
                if (entriesArr == IntPtr.Zero)
                    break;

                int len = game.Read<int>(entriesArr + arr_off_len);
                if (len <= 0 || len > 200000)
                    break;

                IntPtr basePtr = entriesArr + arr_data_base;
                for (int i = 0; i < len; i++)
                {
                    IntPtr entry = basePtr + i * stride;
                    int hashCode = game.Read<int>(entry + 0x00);
                    if (hashCode < 0)
                        continue;

                    TechType techType = (TechType)game.Read<int>(entry + keyOffset);
                    int craftCount = game.Read<int>(entry + craftCountOffset);
                    if (techType == TechType.None || craftCount <= 0)
                        continue;

                    result[techType] = craftCount;
                }

                int versionAfter = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : versionBefore;
                if (versionAfter == versionBefore)
                    return result;

                result.Clear();
            }

            return result;
        }

        private bool TryReadPDAEncyclopedia(out List<EncyclopediaEntry> result)
        {
            result = new List<EncyclopediaEntry>();
            IntPtr dict = encyclopediaPtr.New;
            if (dict == IntPtr.Zero)
                return false;

            int stringHeader = game.PointerSize * 2 + 0x4;

            if (gameVersion == GameVersion.Feb2019)
                return TryReadLegacyPDAEncyclopedia(dict, stringHeader, out result);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int versionBefore = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : 0;

                IntPtr entriesArr = game.Read<IntPtr>(dict + dict_off_entries);
                if (entriesArr == IntPtr.Zero)
                    break;

                int len = game.Read<int>(entriesArr + arr_off_len);
                if (len <= 0 || len > 200000)
                    break;

                IntPtr basePtr = entriesArr + arr_data_base;
                const int stride = 24;

                for (int i = 0; i < len; i++)
                {
                    IntPtr entry = basePtr + i * stride;
                    int hashCode = game.Read<int>(entry + 0x00);
                    if (hashCode < 0)
                        continue;

                    IntPtr keyPtr = game.Read<IntPtr>(entry + 0x08);
                    IntPtr valuePtr = game.Read<IntPtr>(entry + 0x10);
                    if (keyPtr == IntPtr.Zero || valuePtr == IntPtr.Zero)
                        continue;

                    string key = game.ReadString(keyPtr + stringHeader, EStringType.UTF16Sized);
                    if (!string.IsNullOrEmpty(key) && Enum.TryParse(key, out EncyclopediaEntry encyEntry))
                        result.Add(encyEntry);
                }

                int versionAfter = dict_off_version != 0 ? game.Read<int>(dict + dict_off_version) : versionBefore;
                if (versionAfter == versionBefore)
                    return true;

                result.Clear();
            }

            return false;
        }

        private bool TryReadLegacyPDAEncyclopedia(IntPtr dict, int stringHeader, out List<EncyclopediaEntry> result)
        {
            result = new List<EncyclopediaEntry>();

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int generationBefore = game.Read<int>(dict + legacyDictionaryGenerationOffset);
                if (!TryReadLegacyDictionaryArrays(dict, out IntPtr linksArray, out IntPtr keysArray, out IntPtr valuesArray, out int touched))
                    return false;

                IntPtr links = linksArray + arr_data_base;
                IntPtr keys = keysArray + arr_data_base;
                IntPtr values = valuesArray + arr_data_base;
                for (int i = 0; i < touched; i++)
                {
                    if (!IsLegacyCollectionSlotOccupied(links, i))
                        continue;

                    IntPtr keyPtr = game.Read<IntPtr>(keys + i * game.PointerSize);
                    IntPtr valuePtr = game.Read<IntPtr>(values + i * game.PointerSize);
                    if (keyPtr == IntPtr.Zero || valuePtr == IntPtr.Zero)
                        continue;

                    string key = game.ReadString(keyPtr + stringHeader, EStringType.UTF16Sized);
                    if (!string.IsNullOrEmpty(key) && Enum.TryParse(key, out EncyclopediaEntry entry))
                        result.Add(entry);
                }

                int generationAfter = game.Read<int>(dict + legacyDictionaryGenerationOffset);
                if (generationAfter == generationBefore)
                    return true;

                result.Clear();
            }

            return false;
        }

        private bool TryReadLegacyDictionaryArrays(
            IntPtr dict,
            out IntPtr linksArray,
            out IntPtr keysArray,
            out IntPtr valuesArray,
            out int touched)
        {
            linksArray = game.Read<IntPtr>(dict + legacyDictionaryLinksOffset);
            keysArray = game.Read<IntPtr>(dict + legacyDictionaryKeysOffset);
            valuesArray = game.Read<IntPtr>(dict + legacyDictionaryValuesOffset);
            touched = game.Read<int>(dict + legacyDictionaryTouchedSlotsOffset);

            if (linksArray == IntPtr.Zero || keysArray == IntPtr.Zero || valuesArray == IntPtr.Zero)
                return false;

            int linksLength = game.Read<int>(linksArray + arr_off_len);
            int keysLength = game.Read<int>(keysArray + arr_off_len);
            int valuesLength = game.Read<int>(valuesArray + arr_off_len);
            int length = Math.Min(linksLength, Math.Min(keysLength, valuesLength));
            return length >= 0 && length <= 200000 && touched >= 0 && touched <= length;
        }

        private bool TryValidateLegacyParallelArrays(IntPtr firstArray, IntPtr secondArray, int touched, out int length)
        {
            length = 0;
            if (firstArray == IntPtr.Zero || secondArray == IntPtr.Zero)
                return false;

            int firstLength = game.Read<int>(firstArray + arr_off_len);
            int secondLength = game.Read<int>(secondArray + arr_off_len);
            length = Math.Min(firstLength, secondLength);
            return length >= 0 && length <= 200000 && touched >= 0 && touched <= length;
        }

        private bool IsLegacyCollectionSlotOccupied(IntPtr linksData, int index)
        {
            const int linkStride = sizeof(int) * 2;
            return (game.Read<int>(linksData + index * linkStride) & int.MinValue) != 0;
        }

        private bool TryReadCompletedStoryGoals(out HashSet<string> result, out string failureReason)
        {
            result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            failureReason = string.Empty;

            if (completedStoryGoalsPtr == null)
            {
                failureReason = "completed-goals pointer was not created.";
                return false;
            }

            IntPtr hashSetPtr = completedStoryGoalsPtr?.New ?? IntPtr.Zero;
            if (hashSetPtr == IntPtr.Zero)
            {
                failureReason = "StoryGoalManager.main or completedGoals is not available yet.";
                return false;
            }

            int stringHeader = game.PointerSize * 2 + 0x4;
            if (gameVersion == GameVersion.Feb2019)
            {
                if (!TryReadStoryGoalsFromStringArray(hashSetPtr, legacyHashSetSlotsOffset, stringHeader, out result, true))
                {
                    failureReason = "February 2019 completedGoals slots are not available yet.";
                    return false;
                }

                storyGoalSlotsOffset = legacyHashSetSlotsOffset;
                storyGoalUsesStringArray = true;
                if (!string.Equals(storyGoalReaderMode, "legacy-string-array@0x20", StringComparison.Ordinal))
                {
                    storyGoalReaderMode = "legacy-string-array@0x20";
                    logger.Log($"Story goal reader selected {storyGoalReaderMode} ({result.Count} goals).");
                }
                return true;
            }

            if (storyGoalSlotsOffset != 0)
            {
                bool readCachedLayout = storyGoalUsesStringArray
                    ? TryReadStoryGoalsFromStringArray(hashSetPtr, storyGoalSlotsOffset, stringHeader, out result)
                    : TryReadStoryGoalsFromSlotArray(hashSetPtr, storyGoalSlotsOffset, stringHeader, out result);
                if (readCachedLayout)
                    return true;

                storyGoalReaderMode = string.Empty;
                storyGoalSlotsOffset = 0;
                storyGoalUsesStringArray = false;
            }

            var candidates = new List<(HashSet<string> Goals, string Mode, int Score, int Offset, bool UsesStringArray)>();
            foreach (int slotsOffset in new[] { hashset_off_slots, 0x18, 0x20, 0x10 }.Where(offset => offset != 0).Distinct())
            {
                if (TryReadStoryGoalsFromSlotArray(hashSetPtr, slotsOffset, stringHeader, out HashSet<string> slotGoals))
                    candidates.Add((slotGoals, $"slot-array@0x{slotsOffset:X}", ScoreStoryGoalSet(slotGoals), slotsOffset, false));

                if (TryReadStoryGoalsFromStringArray(hashSetPtr, slotsOffset, stringHeader, out HashSet<string> stringGoals))
                    candidates.Add((stringGoals, $"string-array@0x{slotsOffset:X}", ScoreStoryGoalSet(stringGoals), slotsOffset, true));
            }

            if (candidates.Count == 0)
            {
                failureReason = "no valid Story Goal strings were found in completedGoals.";
                return false;
            }

            var best = candidates
                .OrderByDescending(candidate => candidate.Score)
                .ThenByDescending(candidate => candidate.Goals.Count)
                .First();

            result = best.Goals;
            storyGoalSlotsOffset = best.Offset;
            storyGoalUsesStringArray = best.UsesStringArray;
            if (!string.Equals(storyGoalReaderMode, best.Mode, StringComparison.Ordinal))
            {
                storyGoalReaderMode = best.Mode;
                logger.Log($"Story goal reader selected {storyGoalReaderMode} ({result.Count} goals).");
            }

            return true;
        }

        private bool TryReadStoryGoalsFromSlotArray(IntPtr hashSetPtr, int slotsOffset, int stringHeader, out HashSet<string> result)
        {
            result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IntPtr slotsArray = game.Read<IntPtr>(hashSetPtr + slotsOffset);
            if (slotsArray == IntPtr.Zero)
                return false;

            int length = game.Read<int>(slotsArray + arr_off_len);
            if (length <= 0 || length > 200000)
                return false;

            int slotStride = game.PointerSize == 8 ? 0x10 : 0x0C;
            IntPtr firstSlot = slotsArray + arr_data_base;
            for (int i = 0; i < length; i++)
            {
                IntPtr slot = firstSlot + i * slotStride;
                if (game.Read<int>(slot) < 0)
                    continue;

                IntPtr valuePtr = game.Read<IntPtr>(slot + 0x08);
                if (TryReadStoryGoalKey(valuePtr, stringHeader, out string goal))
                    result.Add(goal);
            }

            return result.Count > 0;
        }

        private bool TryReadStoryGoalsFromStringArray(
            IntPtr hashSetPtr,
            int slotsOffset,
            int stringHeader,
            out HashSet<string> result,
            bool allowEmpty = false)
        {
            result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IntPtr stringArray = game.Read<IntPtr>(hashSetPtr + slotsOffset);
            if (stringArray == IntPtr.Zero)
                return false;

            int length = game.Read<int>(stringArray + arr_off_len);
            if (length <= 0 || length > 200000)
                return false;

            IntPtr firstString = stringArray + arr_data_base;
            for (int i = 0; i < length; i++)
            {
                IntPtr valuePtr = game.Read<IntPtr>(firstString + i * game.PointerSize);
                if (TryReadStoryGoalKey(valuePtr, stringHeader, out string goal))
                    result.Add(goal);
            }

            return allowEmpty || result.Count > 0;
        }

        private bool TryReadStoryGoalKey(IntPtr valuePtr, int stringHeader, out string goal)
        {
            goal = string.Empty;
            if (valuePtr == IntPtr.Zero)
                return false;

            try
            {
                goal = game.ReadString(valuePtr + stringHeader, EStringType.UTF16Sized);
                return IsLikelyStoryGoalKey(goal);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsLikelyStoryGoalKey(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
                return false;

            return value.All(character =>
                char.IsLetterOrDigit(character)
                || character == '_'
                || character == '.'
                || character == '-');
        }

        private static int ScoreStoryGoalSet(HashSet<string> goals)
        {
            int score = goals.Count;
            foreach (string goal in goals)
            {
                if (TryParseStoryGoal(goal, out _))
                    score += 100;
                else if (goal.StartsWith("On", StringComparison.OrdinalIgnoreCase)
                    || goal.StartsWith("Log_", StringComparison.OrdinalIgnoreCase)
                    || goal.StartsWith("Call_", StringComparison.OrdinalIgnoreCase)
                    || goal.StartsWith("Scan_", StringComparison.OrdinalIgnoreCase))
                    score += 3;
            }

            return score;
        }

        private static bool TryParseStoryGoal(string value, out StoryGoal goal)
        {
            return Enum.TryParse(value, true, out goal)
                && goal != StoryGoal.None
                && Enum.IsDefined(typeof(StoryGoal), goal);
        }

    }

    public class InvChangeInfo
    {
        public int Count { get; set; }
        public Stopwatch ElapsedTime { get; }

        public InvChangeInfo(int count, Stopwatch elapsedTime)
        {
            Count = count;
            ElapsedTime = elapsedTime ?? throw new ArgumentNullException(nameof(elapsedTime));
        }
    }

    internal sealed class InventorySnapshot
    {
        public InventorySnapshot(Dictionary<TechType, int> counts, int slotsUsed, bool isValid)
        {
            Counts = counts ?? throw new ArgumentNullException(nameof(counts));
            SlotsUsed = slotsUsed;
            IsValid = isValid;
        }

        public Dictionary<TechType, int> Counts { get; }
        public int SlotsUsed { get; }
        public bool IsValid { get; }
    }
}
