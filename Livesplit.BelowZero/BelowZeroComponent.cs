using LiveSplit.Model;
using LiveSplit.Options;
using LiveSplit.BelowZero.RichPresence;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Xml;
using Voxif.AutoSplitter;
using Voxif.IO;

namespace LiveSplit.BelowZero
{
    public class BelowZeroComponent : Voxif.AutoSplitter.Component
    {
        private readonly BelowZeroMemory memory;
        private readonly LiveSplitState _state;
        private readonly TimerModel timerModel;
        private readonly BelowZeroRichPresence richPresence;
        private string lastUpdateState = string.Empty;
        private string lastOrderedSplitDescription = string.Empty;
        private readonly HashSet<BelowZeroSplit> alreadySplit = new HashSet<BelowZeroSplit>();
        private bool survivalStartArmed;

        public BelowZeroComponent(LiveSplitState state) : base(state)
        {
            string logFilePath = Path.GetFullPath("_" + Factory.ExAssembly.GetName().Name.Substring(10) + ".log");
            logger =
#if DEBUG || LOG
                new CompositeLogger(
                    new ConsoleLogger(),
                    new FileLogger(logFilePath));
#else
                new FileLogger(logFilePath);
#endif
            logger.StartLogger();
            logger.Log($"Logger started. File: {logFilePath}");
            logger.Log($"Component version: {Factory.ExAssembly.GetName().Version}");

            Localization.Load();
            _state = state;
            settings = new BelowZeroSettings(state);
            memory = new BelowZeroMemory(logger, settings);
            memory.OnExit += ResetSurvivalStartState;
            timerModel = new TimerModel { CurrentState = state };
            richPresence = new BelowZeroRichPresence(
                _state,
                memory,
                settings,
                () => survivalStartArmed,
                logger);
        }

        public override XmlNode GetSettings(XmlDocument document)
        {
            XmlNode root = base.GetSettings(document);

            XmlElement discordStatus = document.CreateElement("DiscordStatus");
            discordStatus.InnerText = settings.DiscordStatusEnabled.ToString();

            root.AppendChild(discordStatus);
            return root;
        }

        public override void SetSettings(XmlNode settingsNode)
        {
            base.SetSettings(settingsNode);

            bool enabled = true;
            XmlNode discordStatus = settingsNode?.SelectSingleNode(".//DiscordStatus");
            if (discordStatus != null && bool.TryParse(discordStatus.InnerText, out bool savedValue))
                enabled = savedValue;

            settings.SetDiscordStatusEnabled(enabled);
        }

        private void LogUpdateState(string state)
        {
            if (lastUpdateState == state)
                return;

            lastUpdateState = state;
            logger.Log(state);
        }

        private bool MarkStarted(string reason)
        {
            logger.Log(reason);
            memory.startedTimerBefore = true;
            return true;
        }

        private void LogOrderedSplit(BelowZeroSplit split)
        {
            if (!(BelowZeroSettings.OrderedAutoSplits || BelowZeroSettings.OrderedLiveSplit))
            {
                lastOrderedSplitDescription = string.Empty;
                return;
            }

            string description = split?.GetDescription() ?? split?.SplitName.ToString() ?? "Unknown Split";
            if (description == lastOrderedSplitDescription)
                return;

            lastOrderedSplitDescription = description;
            logger.Log($"Ordered split armed: {description}");
        }

        private bool TryInputStart()
        {
            bool inputEnabled = memory.PlayerControllerInputEnabled?.New ?? false;

            if (memory.HorizontalMovementStarted())
                return MarkStarted("Start of Move");

            if (memory.GameVersion == GameVersion.Feb2019
                && memory.PlayerMovedHorizontally())
                return MarkStarted("Start of First Actual Movement");

            if (inputEnabled && memory.PlayerJumped())
                return MarkStarted("Start of Jump");

            if (memory.PDAOpenedOrClosed())
                return MarkStarted("Start of PDA Open/Close");

            if (inputEnabled && memory.PickedUpSnowball())
                return MarkStarted("Start of Snowball Pickup");

            if (inputEnabled && memory.BuilderMenuOpened())
                return MarkStarted("Start of Builder Menu");

            if (memory.CraftingMenuOpened())
                return MarkStarted("Start of Crafting Menu");

            return false;
        }

        private void UpdateSurvivalStartState()
        {
            if (!settings.IntroStart)
            {
                ResetSurvivalStartState();
                return;
            }

            bool shouldArm = memory.GameVersion == GameVersion.Feb2019
                ? memory.February2019SurvivalStartArmTriggered()
                : (memory.IsIntroCinematicActive?.New ?? false)
                    || memory.IsIntroSetupTransitionActive;

            if (!survivalStartArmed && shouldArm)
            {
                survivalStartArmed = true;
                logger.Log(memory.GameVersion == GameVersion.Feb2019
                    ? "Survival Start armed: February 2019 intro reached the stand-up phase."
                    : "Survival Start armed: intro cinematic/setup transition started.");
            }
        }

        private bool TrySurvivalStart()
        {
            if (!survivalStartArmed)
                return false;

            if (memory.GameVersion == GameVersion.Feb2019)
            {
                if (memory.IntroCinematicEnded())
                    return MarkStarted("Survival Start: February 2019 waking cinematic ended");

                return false;
            }

            bool cinematicEnded = !(memory.IsIntroCinematicActive?.New ?? true)
                && !(memory.IsLoadingScreenShowing?.New ?? true);

            if (cinematicEnded && memory.PlayerMovedHorizontally())
                return MarkStarted("Survival Start: first actual horizontal player movement");

            if (memory.IntroCompleted())
                return MarkStarted("Survival Start fallback: intro completed and gameplay resumed");

            return false;
        }

        private void ResetSurvivalStartState()
        {
            survivalStartArmed = false;
        }

        public override bool Update()
        {
            bool ok;

            try
            {
                ok = memory.Update();
            }
            catch (Win32Exception ex)
            {
                richPresence.Update();
                logger.Log($"Win32Exception in memory.Update: {ex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                richPresence.Update();
                logger.Log($"Unexpected exception in memory.Update: {ex}");
                return false;
            }

            if (!ok)
            {
                // This allows Discord to show the lingering fallback while
                // the game process exists but Below Zero's pointers are still
                // initializing. If the process does not exist, Update()
                // clears the Rich Presence normally.
                richPresence.Update();
                LogUpdateState("Waiting for Subnautica Below Zero process or pointer initialization.");
                return false;
            }

            if (!memory.pointersInitialized)
            {
                richPresence.Update();
                LogUpdateState("Waiting for pointer initialization.");
                return false;
            }
            LogUpdateState("Autosplitter update loop active.");

            if (memory.BiomeString.Changed)
                logger.Log($"Biome changed: {memory.BiomeString.Old} -> {memory.BiomeString.New}");

            richPresence.Update();
            TryResetOnMainMenu();

            return true;
        }

        public override bool Start()
        {
            if (memory.startedTimerBefore
                || !memory.pointersInitialized
                || !settings.StartEnabled
                || memory.IsLeavingSave
                || memory.IsApplicationQuitting)
                return false;

            if (memory.isInMainMenu)
            {
                ResetSurvivalStartState();
                return false;
            }

            UpdateSurvivalStartState();

            if (settings.IntroStart
                && survivalStartArmed
                && TrySurvivalStart())
                return true;

            if (!settings.CreativeStart)
                return false;

            if (memory.GameVersion == GameVersion.Feb2019)
            {
                if (!memory.IsGameplayReadyForInputStart())
                    return false;
            }
            else if (memory.PlayerMain?.New == IntPtr.Zero
                || (memory.IsLoadingScreenShowing?.New ?? true)
                || (memory.IsIntroCinematicActive?.New ?? true)
                || !(memory.PlayerControllerInputEnabled?.New ?? false))
            {
                return false;
            }

            return TryInputStart();
        }

        public override bool Split()
        {
            if (!memory.pointersInitialized || !memory.CanSplit || _state.CurrentPhase != TimerPhase.Running)
                return false;

            IReadOnlyList<BelowZeroSplit> splits = settings.Splits;
            
            for (int i = 0; i < splits.Count; i++)
            {
                if ((BelowZeroSettings.OrderedAutoSplits && i != alreadySplit.Count) || (BelowZeroSettings.OrderedLiveSplit && i != _state.CurrentSplitIndex))
                    continue;

                BelowZeroSplit split = splits[i];
                LogOrderedSplit(split);

                IEnumerable<BelowZeroSplit> conditionsSplits = GetAllConditions(split);
                bool allConditionsMet = true;

                foreach (BelowZeroSplit conditionSplit in conditionsSplits)
                {
                    memory.CurrentSplitToCheck = conditionSplit;
                    if (memory.subConditions.TryGetValue(conditionSplit.SplitName, out Func<bool> subCondition) && !subCondition())
                    {
                        allConditionsMet = false;
                        break;
                    }
                }

                memory.CurrentSplitToCheck = split;
                if (allConditionsMet 
                    && memory.splitConditions.TryGetValue(split.SplitName, out Func<bool> condition)
                    && condition()
                    && !(split.OnlySplitOnce && !BelowZeroSettings.OrderedAutoSplits && !BelowZeroSettings.OrderedLiveSplit && alreadySplit.Contains(split)))
                {
                    alreadySplit.Add(split);
                    logger.Log($"{split.GetDescription()} triggered");
                    return true;
                }
            }
            return false;
        }

        public static IEnumerable<BelowZeroSplit> GetAllConditions(BelowZeroSplit split)
        {
            if (split?.Conditions == null)
                yield break;

            foreach (BelowZeroSplit condition in split.Conditions.Where(condition => condition.IsSubCondition))
            {
                yield return condition;

                foreach (BelowZeroSplit nested in GetAllConditions(condition))
                    yield return nested;
            }
        }

        public override bool Loading() => false;

        private void TryResetOnMainMenu()
        {
            if (!settings.Reset
                || _state.CurrentPhase == TimerPhase.NotRunning
                || memory.wasInMainMenu
                || !memory.isInMainMenu)
                return;

            Form ui = _state.Form;
            Action doReset = () =>
            {
                bool goldSegment = false;
                for (int index = 0; index < _state.Run.Count; index++)
                {
                    if (LiveSplitStateHelper.CheckBestSegment(_state, index, _state.CurrentTimingMethod))
                    {
                        goldSegment = true;
                        break;
                    }
                }

                bool save = true;
                if (settings.AskForGoldSave && goldSegment)
                {
                    DialogResult r = MessageBox.Show(
                        ui,
                        "Save splits before resetting?",
                        "Reset",
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);

                    if (r == DialogResult.Cancel)
                        return;

                    save = (r == DialogResult.Yes);
                }

                timerModel.Reset(save);
                logger.Log("Reset at main menu");
            };

            if (ui.InvokeRequired)
                ui.BeginInvoke(doReset);
            else
                doReset();
        }

        public override void OnReset()
        {
            alreadySplit.Clear();
            lastOrderedSplitDescription = string.Empty;
            ResetSurvivalStartState();
            memory.ResetRunState();
            logger.Log("Run state cleared on timer reset.");
        }

        public override void Dispose()
        {
            richPresence?.Dispose();
            memory.Dispose();
            base.Dispose();
        }
    }
}
