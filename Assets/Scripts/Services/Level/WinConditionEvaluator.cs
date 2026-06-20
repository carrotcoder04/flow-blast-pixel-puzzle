using FlowBlast.Services.Block;
using FlowBlast.Services.Belt;

namespace FlowBlast.Services.Level
{
    public sealed class WinConditionEvaluator
    {
        private readonly BlockSpawnService blockSpawnService;
        private readonly BoxConveyorSlotService boxConveyorSlotService;

        public WinConditionEvaluator(
            BlockSpawnService blockSpawnService,
            BoxConveyorSlotService boxConveyorSlotService)
        {
            this.blockSpawnService = blockSpawnService;
            this.boxConveyorSlotService = boxConveyorSlotService;
        }

        public bool IsWin(int completedBoxCount, int requiredBoxCount)
        {
            if (completedBoxCount < requiredBoxCount)
            {
                return false;
            }

            if (boxConveyorSlotService.ActiveCount > 0)
            {
                return false;
            }

            if (blockSpawnService.HasActiveBlocks())
            {
                return false;
            }

            return true;
        }
    }
}
