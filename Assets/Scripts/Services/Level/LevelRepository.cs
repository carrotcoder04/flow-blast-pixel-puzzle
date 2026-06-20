using FlowBlast.Data;

namespace FlowBlast.Services.Level
{
    public sealed class LevelRepository : ILevelRepository
    {
        private readonly LevelData defaultLevel;
        private readonly LevelData[] levelSources;

        public LevelRepository(LevelData defaultLevel, LevelData[] levelSources)
        {
            this.defaultLevel = defaultLevel;
            this.levelSources = levelSources;
        }

        public LevelData GetLevel(string levelId)
        {
            if (levelSources != null)
            {
                for (int i = 0; i < levelSources.Length; i++)
                {
                    LevelData level = levelSources[i];

                    if (level != null && level.LevelId == levelId)
                    {
                        return level;
                    }
                }
            }

            if (defaultLevel != null && defaultLevel.LevelId == levelId)
            {
                return defaultLevel;
            }

            return defaultLevel;
        }

        public LevelData GetNextLevel(LevelData currentLevel)
        {
            if (currentLevel == null || levelSources == null || levelSources.Length == 0)
            {
                return null;
            }

            for (int i = 0; i < levelSources.Length - 1; i++)
            {
                LevelData level = levelSources[i];

                if (level != null && level.LevelId == currentLevel.LevelId)
                {
                    return levelSources[i + 1];
                }
            }

            return null;
        }
    }
}
