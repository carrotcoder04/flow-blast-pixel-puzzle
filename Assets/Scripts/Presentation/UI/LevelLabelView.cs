using FlowBlast.Core.Events;
using TMPro;
using UnityEngine;

namespace FlowBlast.Presentation.UI
{
    public sealed class LevelLabelView : MonoBehaviour
    {
        [SerializeField] private TextMeshProUGUI levelText;
        [SerializeField] private string format = "Level {0}";

        private IGameEventBus eventBus;

        public void Initialize(IGameEventBus gameEventBus)
        {
            if (eventBus != null)
            {
                eventBus.Unsubscribe<LevelStartedEvent>(OnLevelStarted);
            }

            eventBus = gameEventBus;
            eventBus?.Subscribe<LevelStartedEvent>(OnLevelStarted);
        }

        private void OnDestroy()
        {
            eventBus?.Unsubscribe<LevelStartedEvent>(OnLevelStarted);
        }

        private void OnLevelStarted(LevelStartedEvent gameEvent)
        {
            if (levelText == null)
            {
                return;
            }

            levelText.text = string.Format(format, gameEvent.LevelId);
        }
    }
}
