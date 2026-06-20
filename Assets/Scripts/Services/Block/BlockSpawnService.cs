using System.Collections.Generic;
using FlowBlast.Core.Constants;
using FlowBlast.Core.Enums;
using FlowBlast.Data;
using FlowBlast.Domain;
using FlowBlast.Patterns.Factory;
using FlowBlast.Presentation;
using FlowBlast.Presentation.Block;
using FlowBlast.Services.Belt;
using FlowBlast.Services.Box;
using UnityEngine;

namespace FlowBlast.Services.Block
{
    public sealed class BlockSpawnService
    {
        private readonly BlockFactory blockFactory;
        private readonly IBeltPath beltPath;
        private readonly BeltFollowerRegistry followerRegistry;
        private readonly BoxCollectionService boxCollectionService;
        private readonly BlockCollectPresentationService blockCollectPresentationService;
        private readonly BoxBlastService boxBlastService;

        private readonly List<BlockRuntimeEntry> activeBlocks = new List<BlockRuntimeEntry>();
        private readonly List<LevelBlockSpawnRow> blockSpawnRows = new List<LevelBlockSpawnRow>();
        private readonly HashSet<int> missedCollectionBlockIds = new HashSet<int>();

        private int sequenceIndex;
        private int blocksInFlightCount;
        private int laneCount = GameConstants.BeltLaneCount;
        private float rowSpacing = GameConstants.FallbackBlockSpacing;
        private float laneSpacing = GameConstants.FallbackBlockSpacing;
        private QueueBlockDisplayService queueDisplayService;

        public BlockSpawnService(
            BlockFactory blockFactory,
            IBeltPath beltPath,
            BeltFollowerRegistry followerRegistry,
            BoxCollectionService boxCollectionService,
            BlockCollectPresentationService blockCollectPresentationService,
            BoxBlastService boxBlastService)
        {
            this.blockFactory = blockFactory;
            this.beltPath = beltPath;
            this.followerRegistry = followerRegistry;
            this.boxCollectionService = boxCollectionService;
            this.blockCollectPresentationService = blockCollectPresentationService;
            this.boxBlastService = boxBlastService;
        }

        public void SetQueueDisplayService(QueueBlockDisplayService service)
        {
            queueDisplayService = service;
            queueDisplayService?.ConfigureLayout(rowSpacing, laneCount, laneSpacing);
        }

        public void ConfigureBlockSpacing(float spacing)
        {
            rowSpacing = Mathf.Max(0.01f, spacing);
            laneSpacing = rowSpacing;
        }

        public void ConfigureBeltLanes(int totalLanes)
        {
            laneCount = Mathf.Max(1, totalLanes);
        }

        public int BacklogCount
        {
            get
            {
                int beltCapacity = GetBeltCapacity();

                if (beltCapacity <= 0)
                {
                    return activeBlocks.Count;
                }

                return Mathf.Max(0, activeBlocks.Count - beltCapacity);
            }
        }

        public void LoadSequence(IReadOnlyList<LevelBlockSpawnRow> spawnRows)
        {
            queueDisplayService?.Clear();
            ClearActiveBlocks();
            blockFactory.RecyclePool();
            blockSpawnRows.Clear();
            missedCollectionBlockIds.Clear();
            sequenceIndex = 0;
            blocksInFlightCount = 0;

            if (beltPath is BeltPath beltPathComponent)
            {
                beltPathComponent.EnsureInitialized();
            }

            if (beltPath.TotalLength <= Mathf.Epsilon)
            {
                Debug.LogWarning("[FlowBlast] Belt path length is 0. Assign at least 2 waypoints on BeltPath.");
            }

            if (spawnRows != null)
            {
                for (int i = 0; i < spawnRows.Count; i++)
                {
                    blockSpawnRows.Add(spawnRows[i]);
                }
            }

            PrewarmBelt();
        }

        public void TickCollection()
        {
            for (int i = activeBlocks.Count - 1; i >= 0; i--)
            {
                BlockRuntimeEntry entry = activeBlocks[i];

                if (!entry.View.IsActiveOnBelt)
                {
                    continue;
                }

                if (!boxCollectionService.TryCollect(entry.Model, entry.View.BeltDistance, out BoxModel collectedBox))
                {
                    continue;
                }

                missedCollectionBlockIds.Remove(entry.Model.Id);
                followerRegistry.Unregister(entry.View);
                activeBlocks.RemoveAt(i);
                blocksInFlightCount++;

                blockCollectPresentationService.PlayCollect(
                    entry.View,
                    collectedBox.Id,
                    () =>
                    {
                        blocksInFlightCount--;
                        // blockFactory.ConsumeView(entry.View);
                    });

                if (collectedBox.IsFull())
                {
                    boxBlastService.TryBlast(collectedBox);
                }
            }

            MaintainBeltCoverage();
        }

        public bool HasActiveBlocks()
        {
            return activeBlocks.Count > 0 || blocksInFlightCount > 0;
        }

        public bool HasRemainingSequence()
        {
            return sequenceIndex < blockSpawnRows.Count;
        }

        public bool IsBeltFull()
        {
            int beltCapacity = GetBeltCapacity();
            return beltCapacity > 0 && activeBlocks.Count >= beltCapacity;
        }

        public int CountActiveBlocksMatching(BoxVisualProfile visualProfile, BlockColor color)
        {
            int count = 0;
            for (int i = 0; i < activeBlocks.Count; i++)
            {
                if (IsMatching(activeBlocks[i].Model.VisualProfile, activeBlocks[i].Model.Color, visualProfile, color))
                {
                    count++;
                }
            }

            return count;
        }

        public int CountAvailableBlocksMatching(BoxVisualProfile visualProfile, BlockColor color)
        {
            int count = 0;

            for (int i = 0; i < activeBlocks.Count; i++)
            {
                if (IsMatching(activeBlocks[i].Model.VisualProfile, activeBlocks[i].Model.Color, visualProfile, color))
                {
                    count++;
                }
            }

            for (int rowIndex = sequenceIndex; rowIndex < blockSpawnRows.Count; rowIndex++)
            {
                LevelBlockSpawnRow row = blockSpawnRows[rowIndex];

                if (row == null)
                {
                    continue;
                }

                for (int laneIndex = 0; laneIndex < laneCount; laneIndex++)
                {
                    BoxVisualProfile laneProfile = row.GetLaneProfile(laneIndex);

                    if (laneProfile != null && IsMatching(laneProfile, laneProfile.BlockColor, visualProfile, color))
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        public bool HasMissedCollectionBlock()
        {
            return missedCollectionBlockIds.Count > 0;
        }

        public void ResetMissedCollectionBlocks()
        {
            missedCollectionBlockIds.Clear();
        }

        public void RewindMissedCollectionBlocks()
        {
            if (missedCollectionBlockIds.Count == 0)
            {
                return;
            }

            float collectionDistance = boxCollectionService.GetCollectionPointDistance();
            float rewindDistance = Mathf.Max(
                GameConstants.CollectionDistanceThreshold * 4f,
                rowSpacing * laneCount * 8f);
            float revivedDistance = collectionDistance - rewindDistance;

            for (int i = 0; i < activeBlocks.Count; i++)
            {
                BlockRuntimeEntry entry = activeBlocks[i];

                if (!missedCollectionBlockIds.Contains(entry.Model.Id))
                {
                    continue;
                }

                entry.View.SetBeltDistance(revivedDistance);
            }

            missedCollectionBlockIds.Clear();
        }

        private void PrewarmBelt()
        {
            MaintainBeltCoverage();
        }

        private void MaintainBeltCoverage()
        {
            int missingRows = GetMissingRowCount();

            while (missingRows > 0 && HasRemainingSequence())
            {
                if (!TryConsumeNextRow(out LevelBlockSpawnRow spawnRow))
                {
                    break;
                }

                float spawnDistance = GetNextSpawnDistance();

                if (!SpawnRow(spawnRow, spawnDistance))
                {
                    break;
                }

                missingRows--;
            }

            queueDisplayService?.Refresh(blockSpawnRows, sequenceIndex);
        }

        private int GetMissingRowCount()
        {
            int beltCapacity = GetBeltCapacity();

            if (beltCapacity <= 0)
            {
                return 0;
            }

            int missingBlocks = Mathf.Max(0, beltCapacity - activeBlocks.Count);
            return missingBlocks / laneCount;
        }

        private int GetBeltCapacity()
        {
            return BeltLaneLayout.GetTotalBlockCapacity(
                beltPath.TotalLength,
                rowSpacing,
                laneCount);
        }

        private float GetNextSpawnDistance()
        {
            if (activeBlocks.Count == 0)
            {
                return 0f;
            }

            float minimumDistance = activeBlocks[0].View.BeltDistance;

            for (int i = 1; i < activeBlocks.Count; i++)
            {
                float currentDistance = activeBlocks[i].View.BeltDistance;

                if (currentDistance < minimumDistance)
                {
                    minimumDistance = currentDistance;
                }
            }

            return minimumDistance - rowSpacing;
        }

        private bool SpawnRow(LevelBlockSpawnRow spawnRow, float rowDistance)
        {
            if (spawnRow == null)
            {
                return false;
            }

            bool spawnedAny = false;

            for (int laneIndex = 0; laneIndex < laneCount; laneIndex++)
            {
                BoxVisualProfile visualProfile = spawnRow.GetLaneProfile(laneIndex);

                if (visualProfile == null)
                {
                    continue;
                }

                BlockModel model = blockFactory.CreateModel(visualProfile);

                if (!blockFactory.TryCreateView(model, out BlockView view))
                {
                    break;
                }

                view.ActivateOnBelt(rowDistance, laneIndex, laneCount, laneSpacing);
                followerRegistry.Register(view);
                activeBlocks.Add(new BlockRuntimeEntry(model, view));
                spawnedAny = true;
            }

            return spawnedAny;
        }

        private static bool IsMatching(
            BoxVisualProfile blockVisualProfile,
            BlockColor blockColor,
            BoxVisualProfile targetVisualProfile,
            BlockColor targetColor)
        {
            if (targetVisualProfile != null || blockVisualProfile != null)
            {
                return blockVisualProfile == targetVisualProfile;
            }

            return blockColor == targetColor;
        }

        private void ReleaseBlockAt(int index)
        {
            BlockRuntimeEntry entry = activeBlocks[index];
            followerRegistry.Unregister(entry.View);
            blockFactory.ReleaseView(entry.View);
            activeBlocks.RemoveAt(index);
        }

        private void ClearActiveBlocks()
        {
            for (int i = activeBlocks.Count - 1; i >= 0; i--)
            {
                ReleaseBlockAt(i);
            }
        }

        private bool TryConsumeNextRow(out LevelBlockSpawnRow spawnRow)
        {
            spawnRow = null;

            if (sequenceIndex >= blockSpawnRows.Count)
            {
                return false;
            }

            spawnRow = blockSpawnRows[sequenceIndex];
            sequenceIndex++;

            return spawnRow != null;
        }

        private readonly struct BlockRuntimeEntry
        {
            public BlockModel Model { get; }
            public BlockView View { get; }

            public BlockRuntimeEntry(BlockModel model, BlockView view)
            {
                Model = model;
                View = view;
            }
        }
    }
}
