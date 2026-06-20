using System.Collections.Generic;
using FlowBlast.Core.Enums;
using FlowBlast.Data;
using FlowBlast.Domain;
using FlowBlast.Services.Belt;
using FlowBlast.Services.Block;
using FlowBlast.Services.Box;
using UnityEngine;

namespace FlowBlast.Services.Level
{
    public sealed class LoseConditionEvaluator
    {
        private readonly BlockSpawnService blockSpawnService;
        private readonly BoxRegistryService boxRegistryService;
        private readonly BoxConveyorSlotService boxConveyorSlotService;
        private int maxBacklogBlocks;
        private int currentMaxBacklogBlocks;

        public LoseConditionEvaluator(
            BlockSpawnService blockSpawnService,
            BoxRegistryService boxRegistryService,
            BoxConveyorSlotService boxConveyorSlotService,
            int maxBacklogBlocks)
        {
            this.blockSpawnService = blockSpawnService;
            this.boxRegistryService = boxRegistryService;
            this.boxConveyorSlotService = boxConveyorSlotService;
            this.maxBacklogBlocks = maxBacklogBlocks;
            currentMaxBacklogBlocks = maxBacklogBlocks;
        }

        public void Reset()
        {
            blockSpawnService.ResetMissedCollectionBlocks();
            currentMaxBacklogBlocks = maxBacklogBlocks;
        }

        public void Reset(int newMaxBacklogBlocks)
        {
            blockSpawnService.ResetMissedCollectionBlocks();
            maxBacklogBlocks = newMaxBacklogBlocks;
            currentMaxBacklogBlocks = maxBacklogBlocks;
        }

        public void ApplyReviveBonus(int bonusBacklogBlocks)
        {
            currentMaxBacklogBlocks += bonusBacklogBlocks;
        }

        public bool IsLose(out string reason)
        {
            if (HasImpossibleBoxDemand())
            {
                reason = "Not enough matching blocks remain to fill the boxes.";
                return true;
            }

            if (HasFullBeltDeadlock())
            {
                reason = "Belt is full with no blocks matching any available box.";
                return true;
            }

            if (blockSpawnService.BacklogCount >= currentMaxBacklogBlocks)
            {
                reason = "Belt backlog exceeded.";
                return true;
            }

            reason = string.Empty;
            return false;
        }

        private bool HasImpossibleBoxDemand()
        {
            Dictionary<string, DemandGroup> demandsByKey = new Dictionary<string, DemandGroup>();
            IReadOnlyList<BoxModel> boxes = boxRegistryService.GetAllBoxes();

            for (int i = 0; i < boxes.Count; i++)
            {
                BoxModel box = boxes[i];

                if (box == null || box.IsFull())
                {
                    continue;
                }

                string key = GetMatchKey(box.VisualProfile, box.Color);
                int remainingCapacity = box.Capacity - box.FilledAmount;

                if (!demandsByKey.TryGetValue(key, out DemandGroup demand))
                {
                    demand = new DemandGroup(box.VisualProfile, box.Color);
                }

                demand.RequiredCount += remainingCapacity;
                demandsByKey[key] = demand;
            }

            foreach (DemandGroup demand in demandsByKey.Values)
            {
                int availableCount = blockSpawnService.CountAvailableBlocksMatching(
                    demand.VisualProfile,
                    demand.Color);

                if (availableCount < demand.RequiredCount)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasFullBeltDeadlock()
        {
            if (!blockSpawnService.IsBeltFull())
            {
                return false;
            }
            if (boxConveyorSlotService.HasAvailableSlot())
            {
                return false;
            }
            if (HasActiveBoxMatchingActiveBlock())
            {
                return false;
            }
            return true;
        }


        private bool HasActiveBoxMatchingActiveBlock()
        {
            for (int i = 0; i < boxConveyorSlotService.MaxSlots; i++)
            {
                if (CanAnyActiveBlockFill(boxConveyorSlotService.GetBoxAtSlot(i)))
                {
                    return true;
                }
            }

            return false;
        }

        private bool CanAnyActiveBlockFill(BoxModel box)
        {
            if (box == null || box.IsFull())
            {
                return false;
            }

            var count = blockSpawnService.CountActiveBlocksMatching(box.VisualProfile, box.Color);
            return count > 0;
        }

        private static string GetMatchKey(BoxVisualProfile visualProfile, BlockColor color)
        {
            return visualProfile != null
                ? $"profile:{visualProfile.GetInstanceID()}"
                : $"color:{(int)color}";
        }

        private struct DemandGroup
        {
            public BoxVisualProfile VisualProfile { get; }
            public BlockColor Color { get; }
            public int RequiredCount { get; set; }

            public DemandGroup(BoxVisualProfile visualProfile, BlockColor color)
            {
                VisualProfile = visualProfile;
                Color = color;
                RequiredCount = 0;
            }
        }
    }
}
