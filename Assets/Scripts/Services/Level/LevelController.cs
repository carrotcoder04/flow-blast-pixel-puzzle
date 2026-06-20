using System;
using FlowBlast.Core.Enums;
using FlowBlast.Core.Events;
using FlowBlast.Core.Constants;
using FlowBlast.Data;
using FlowBlast.Domain;
using FlowBlast.Patterns.Command;
using FlowBlast.Presentation.Box;
using FlowBlast.Services.Block;
using FlowBlast.Services.Box;
using FlowBlast.Services.Belt;

namespace FlowBlast.Services.Level
{
    public sealed class LevelController
    {
        private readonly IGameEventBus eventBus;
        private readonly ILevelRepository levelRepository;
        private readonly BoxRegistryService boxRegistryService;
        private readonly BeltMovementService beltMovementService;
        private readonly BoxConveyorMovementService boxConveyorMovementService;
        private readonly BlockSpawnService blockSpawnService;
        private readonly WinConditionEvaluator winConditionEvaluator;
        private readonly LoseConditionEvaluator loseConditionEvaluator;
        private readonly SendBoardBoxToConveyorCommand sendBoardBoxToConveyorCommand;
        private readonly Action<LevelData> prepareLevel;

        private LevelData currentLevel;
        private GamePhase currentPhase = GamePhase.Idle;
        private int requiredBoxCount;
        private int completedBoxCount;
        private int remainingRevives;

        public LevelController(
            IGameEventBus eventBus,
            ILevelRepository levelRepository,
            BoxRegistryService boxRegistryService,
            BeltMovementService beltMovementService,
            BoxConveyorMovementService boxConveyorMovementService,
            BlockSpawnService blockSpawnService,
            WinConditionEvaluator winConditionEvaluator,
            LoseConditionEvaluator loseConditionEvaluator,
            SendBoardBoxToConveyorCommand sendBoardBoxToConveyorCommand,
            Action<LevelData> prepareLevel)
        {
            this.eventBus = eventBus;
            this.levelRepository = levelRepository;
            this.boxRegistryService = boxRegistryService;
            this.beltMovementService = beltMovementService;
            this.boxConveyorMovementService = boxConveyorMovementService;
            this.blockSpawnService = blockSpawnService;
            this.winConditionEvaluator = winConditionEvaluator;
            this.loseConditionEvaluator = loseConditionEvaluator;
            this.sendBoardBoxToConveyorCommand = sendBoardBoxToConveyorCommand;
            this.prepareLevel = prepareLevel;

            eventBus.Subscribe<BoxBlastedEvent>(OnBoxBlasted);
        }

        public GamePhase CurrentPhase => currentPhase;

        public void StartLevel(string levelId)
        {
            LevelData levelData = levelRepository.GetLevel(levelId);

            if (levelData == null)
            {
                return;
            }

            StartLevel(levelData);
        }

        public void StartLevel(LevelData levelData)
        {
            currentLevel = levelData;
            prepareLevel?.Invoke(levelData);
            currentPhase = GamePhase.Playing;
            completedBoxCount = 0;
            requiredBoxCount = boxRegistryService.GetAllBoxes().Count;
            remainingRevives = GameConstants.DefaultMaxRevivesPerLevel;

            beltMovementService.SetSpeed(levelData.BeltSpeed);
            boxConveyorMovementService.SetSpeed(levelData.BeltSpeed);
            boxConveyorMovementService.Reset();
            blockSpawnService.ConfigureBeltLanes(levelData.BeltLaneCount);
            loseConditionEvaluator.Reset(levelData.MaxBacklogBlocks);
            blockSpawnService.LoadSequence(levelData.BlockSpawnRows);
            eventBus.Publish(new LevelStartedEvent(levelData.LevelId));
        }

        public void Tick(float deltaTime)
        {
            beltMovementService.Tick(deltaTime);
            boxConveyorMovementService.Tick(deltaTime);

            if (currentPhase != GamePhase.Playing)
            {
                return;
            }

            blockSpawnService.TickCollection();
            EvaluateEndConditions();
        }

        public bool TrySendBoardBoxToConveyor(BoxModel box)
        {
            if (currentPhase != GamePhase.Playing)
            {
                return false;
            }

            return sendBoardBoxToConveyorCommand.Execute(box);
        }

        public bool CanStartNextLevel()
        {
            return currentPhase == GamePhase.Won
                && levelRepository.GetNextLevel(currentLevel) != null;
        }

        public bool TryStartNextLevel()
        {
            if (!CanStartNextLevel())
            {
                return false;
            }

            LevelData nextLevel = levelRepository.GetNextLevel(currentLevel);
            StartLevel(nextLevel);
            return true;
        }

        public bool CanRevive()
        {
            return currentPhase == GamePhase.Lost
                && currentLevel != null
                && remainingRevives > 0;
        }

        public bool TryRevive()
        {
            if (!CanRevive())
            {
                return false;
            }

            remainingRevives--;
            blockSpawnService.RewindMissedCollectionBlocks();
            loseConditionEvaluator.ApplyReviveBonus(GameConstants.DefaultReviveBacklogBonusBlocks);
            currentPhase = GamePhase.Playing;
            eventBus.Publish(new LevelRevivedEvent(currentLevel.LevelId, remainingRevives));
            return true;
        }

        private void OnBoxBlasted(BoxBlastedEvent gameEvent)
        {
            completedBoxCount++;
        }

        private void EvaluateEndConditions()
        {
            if (loseConditionEvaluator.IsLose(out string loseReason))
            {
                currentPhase = GamePhase.Lost;
                eventBus.Publish(new LevelLostEvent(currentLevel.LevelId, loseReason));
                return;
            }

            if (winConditionEvaluator.IsWin(completedBoxCount, requiredBoxCount))
            {
                currentPhase = GamePhase.Won;
                eventBus.Publish(new LevelWonEvent(currentLevel.LevelId));
            }
        }
    }
}
