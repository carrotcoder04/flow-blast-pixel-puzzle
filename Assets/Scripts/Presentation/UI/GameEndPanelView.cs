using System.Collections;
using FlowBlast.Core.Events;
using FlowBlast.Services.Level;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FlowBlast.Presentation.UI
{
    public sealed class GameEndPanelView : MonoBehaviour
    {
        [Header("Root")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private CanvasGroup panelCanvasGroup;
        [SerializeField] private RectTransform panelTransform;

        [Header("Text")]
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI messageText;
        [SerializeField] private TextMeshProUGUI reviveButtonText;

        [Header("Buttons")]
        [SerializeField] private Button reviveButton;
        [SerializeField] private Button retryButton;
        [SerializeField] private Button nextButton;

        [Header("Effects")]
        [SerializeField] private ParticleSystem winParticleEffect;
        [SerializeField] private float showDelay = 0.75f;
        [SerializeField] private float showTweenDuration = 0.35f;
        [SerializeField] private float hiddenScale = 0.85f;

        [Header("Actions")]
        [SerializeField] private UnityEvent onNextClicked;

        private IGameEventBus eventBus;
        private LevelController levelController;
        private bool isInitialized;
        private Coroutine showCoroutine;

        public void Initialize(IGameEventBus gameEventBus, LevelController controller)
        {
            if (isInitialized)
            {
                Unsubscribe();
            }

            eventBus = gameEventBus;
            levelController = controller;
            isInitialized = true;

            if (reviveButton != null)
            {
                reviveButton.onClick.RemoveListener(OnReviveClicked);
                reviveButton.onClick.AddListener(OnReviveClicked);
            }

            if (retryButton != null)
            {
                retryButton.onClick.RemoveListener(OnRetryClicked);
                retryButton.onClick.AddListener(OnRetryClicked);
            }

            if (nextButton != null)
            {
                nextButton.onClick.RemoveListener(OnNextClicked);
                nextButton.onClick.AddListener(OnNextClicked);
            }

            eventBus?.Subscribe<LevelWonEvent>(OnLevelWon);
            eventBus?.Subscribe<LevelLostEvent>(OnLevelLost);
            eventBus?.Subscribe<LevelRevivedEvent>(OnLevelRevived);
            ResolveMissingReferences();
            Hide();
        }

        private void OnDestroy()
        {
            StopShowCoroutine();
            Unsubscribe();
        }

        private void OnLevelWon(LevelWonEvent gameEvent)
        {
            bool canStartNextLevel = levelController != null && levelController.CanStartNextLevel();
            Show(
                "Level Complete",
                "All boxes are completed.",
                showRevive: false,
                showRetry: false,
                showNext: canStartNextLevel,
                playWinEffect: true);
        }

        private void OnLevelLost(LevelLostEvent gameEvent)
        {
            bool canRevive = levelController != null && levelController.CanRevive();
            Show(
                "Out of Space",
                gameEvent.Reason,
                canRevive,
                showRetry: true,
                showNext: false,
                playWinEffect: false);
        }

        private void OnLevelRevived(LevelRevivedEvent gameEvent)
        {
            Hide();
        }

        private void OnReviveClicked()
        {
            if (levelController != null && levelController.TryRevive())
            {
                Hide();
            }
        }

        private void OnRetryClicked()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            SceneManager.LoadScene(activeScene.buildIndex);
        }

        private void OnNextClicked()
        {
            if (levelController != null && levelController.TryStartNextLevel())
            {
                Hide();
                return;
            }

            if (onNextClicked != null && onNextClicked.GetPersistentEventCount() > 0)
            {
                onNextClicked.Invoke();
                return;
            }

            Hide();
        }

        private void Show(
            string title,
            string message,
            bool showRevive,
            bool showRetry,
            bool showNext,
            bool playWinEffect)
        {
            GameObject root = panelRoot != null ? panelRoot : gameObject;
            StopShowCoroutine();

            if (titleText != null)
            {
                titleText.text = title;
            }

            if (messageText != null)
            {
                messageText.text = message;
            }

            if (reviveButtonText != null)
            {
                reviveButtonText.text = "Revive";
            }

            if (reviveButton != null)
            {
                reviveButton.gameObject.SetActive(showRevive);
                reviveButton.interactable = showRevive;
            }

            if (retryButton != null)
            {
                retryButton.gameObject.SetActive(showRetry);
            }

            if (nextButton != null)
            {
                nextButton.gameObject.SetActive(showNext);
            }

            root.SetActive(true);

            if (panelCanvasGroup != null)
            {
                panelCanvasGroup.alpha = 0f;
                panelCanvasGroup.interactable = false;
                panelCanvasGroup.blocksRaycasts = true;
            }

            if (panelTransform != null)
            {
                panelTransform.localScale = Vector3.one * hiddenScale;
            }

            showCoroutine = StartCoroutine(ShowRoutine(playWinEffect));
        }

        private IEnumerator ShowRoutine(bool playWinEffect)
        {
            if (showDelay > 0f)
            {
                yield return new WaitForSecondsRealtime(showDelay);
            }

            if (playWinEffect && winParticleEffect != null)
            {
                winParticleEffect.Play(true);
            }

            float elapsed = 0f;
            float safeDuration = Mathf.Max(0.01f, showTweenDuration);

            while (elapsed < safeDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float normalizedTime = Mathf.Clamp01(elapsed / safeDuration);
                float easedTime = EaseOutBack(normalizedTime);

                if (panelCanvasGroup != null)
                {
                    panelCanvasGroup.alpha = normalizedTime;
                }

                if (panelTransform != null)
                {
                    panelTransform.localScale = Vector3.one * Mathf.LerpUnclamped(hiddenScale, 1f, easedTime);
                }

                yield return null;
            }

            if (panelCanvasGroup != null)
            {
                panelCanvasGroup.alpha = 1f;
                panelCanvasGroup.interactable = true;
                panelCanvasGroup.blocksRaycasts = true;
            }

            if (panelTransform != null)
            {
                panelTransform.localScale = Vector3.one;
            }

            showCoroutine = null;
        }

        private static float EaseOutBack(float t)
        {
            const float BackOvershoot = 1.70158f;
            float shiftedTime = t - 1f;
            return 1f + shiftedTime * shiftedTime * ((BackOvershoot + 1f) * shiftedTime + BackOvershoot);
        }

        private void Hide()
        {
            StopShowCoroutine();

            if (winParticleEffect != null)
            {
                winParticleEffect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            GameObject root = panelRoot != null ? panelRoot : gameObject;
            root.SetActive(false);
        }

        private void ResolveMissingReferences()
        {
            GameObject root = panelRoot != null ? panelRoot : gameObject;

            if (panelCanvasGroup == null)
            {
                panelCanvasGroup = root.GetComponent<CanvasGroup>();
            }

            if (panelTransform == null)
            {
                panelTransform = root.GetComponent<RectTransform>();
            }
        }

        private void StopShowCoroutine()
        {
            if (showCoroutine == null)
            {
                return;
            }

            StopCoroutine(showCoroutine);
            showCoroutine = null;
        }

        private void Unsubscribe()
        {
            eventBus?.Unsubscribe<LevelWonEvent>(OnLevelWon);
            eventBus?.Unsubscribe<LevelLostEvent>(OnLevelLost);
            eventBus?.Unsubscribe<LevelRevivedEvent>(OnLevelRevived);
            isInitialized = false;
        }
    }
}
