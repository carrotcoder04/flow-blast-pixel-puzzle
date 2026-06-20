using System;
using System.Collections;
using FlowBlast.Core.Constants;
using FlowBlast.Core.Enums;
using FlowBlast.Data;
using FlowBlast.Domain;
using FlowBlast.Patterns.Strategy;
using FlowBlast.Presentation.Belt;
using FlowBlast.Services.Belt;
using TMPro;
using UnityEngine;

namespace FlowBlast.Presentation.Box
{
    public sealed class BoxView : MonoBehaviour, IBeltFollower
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex");

        [SerializeField] private MeshRenderer meshRenderer;
        [SerializeField] private Transform fillIndicator;
        [SerializeField] private BlockColorPalette colorPalette;

        [Header("Progress Label")]
        [SerializeField] private TextMeshPro progressText;

        [Header("Effects")]
        [SerializeField] private ParticleSystem completionParticleEffect;

        [Header("Box Data")]
        [SerializeField] private BlockColor boxColor = BlockColor.Green;
        [SerializeField] private int capacity = GameConstants.DefaultBoxCapacity;
        [SerializeField] private bool isHidden;
        [SerializeField] private int frozenClearsRequired;
        
        private readonly BoxRevealStrategyResolver revealStrategyResolver = new BoxRevealStrategyResolver();
        private const float CollectAreaInset = 0.16f;
        private const float CollectTargetHeight = 0.36f;
        private const float CollectTargetFallbackHalfSize = 0.42f;
        private const float CompletionFlyDuration = 0.55f;
        private const float CompletionFlyHeight = 2.4f;
        private const float CompletionSpinTurns = 1.25f;
        private const float CompletionScaleShrink = 0.18f;

        private BoxModel model;
        private IBeltPath beltPath;
        private IBeltPath boxConveyorPath;
        private Transform beltParent;
        private Transform boxConveyorParent;
        private float beltDistance;
        private int conveyorSlotIndex = -1;
        private bool isActiveOnMainBelt;
        private bool isActiveOnBoxConveyor;
        private bool isFlyingToConveyor;
        private int activeCollectFlightCount;
        private Coroutine flyCoroutine;
        private Coroutine completionCoroutine;
        private Quaternion smoothedRotation;
        private Vector3 defaultFillScale;
        private Transform boxVisualTransform;
        private Vector3 defaultBoxVisualScale;
        private MaterialPropertyBlock propertyBlock;
        private BoxCollider boxCollider;

        public BoxModel Model => model;
        public float BeltDistance => beltDistance;
        public int ConveyorSlotIndex => conveyorSlotIndex;
        public bool IsActiveOnBelt => isActiveOnMainBelt;
        public bool IsActiveOnBoxConveyor => isActiveOnBoxConveyor;
        public bool IsFlyingToConveyor => isFlyingToConveyor;
        public bool HasActiveCollectFlights => activeCollectFlightCount > 0;
        public bool CanReceiveBoardClick =>
            model != null
            && !isActiveOnMainBelt
            && !isActiveOnBoxConveyor
            && !isFlyingToConveyor
            && model.CanSendToBelt();

        private void Awake()
        {
            propertyBlock = new MaterialPropertyBlock();
            boxCollider = GetComponent<BoxCollider>();

            if (meshRenderer != null)
            {
                boxVisualTransform = meshRenderer.transform;
                defaultBoxVisualScale = boxVisualTransform.localScale;
            }

            if (fillIndicator != null)
            {
                defaultFillScale = fillIndicator.localScale;
            }

            UpdateProgressText();
        }

        public void Configure(IBeltPath path, Transform beltParentTransform, BlockColorPalette palette)
        {
            beltPath = path;
            beltParent = beltParentTransform;
            colorPalette = palette;
        }

        public void ConfigureBoxConveyor(IBeltPath path, Transform parent)
        {
            boxConveyorPath = path;
            boxConveyorParent = parent;
        }

        public BoxDefinition CreateDefinition()
        {
            return new BoxDefinition
            {
                Color = boxColor,
                Capacity = capacity,
                IsHidden = isHidden,
                FrozenClearsRequired = frozenClearsRequired
            };
        }

        public void Bind(BoxModel boxModel)
        {
            model = boxModel;
            RefreshPresentation();
        }

        public void RefreshPresentation()
        {
            if (model == null)
            {
                return;
            }

            IBoxRevealStrategy revealStrategy = revealStrategyResolver.Resolve(model);
            BlockColor displayColor = revealStrategy.GetDisplayColor(model);
            Color fallbackColor = displayColor == BlockColor.None
                ? Color.gray
                : colorPalette.GetUnityColor(displayColor);

            if (model.VisualProfile != null && displayColor != BlockColor.None)
            {
                ApplyVisualProfile(model.VisualProfile, fallbackColor);
            }
            else
            {
                ApplyColor(fallbackColor);
            }

            UpdateFillIndicator();
            UpdateProgressText();
        }

        public void RegisterCollectFlight()
        {
            activeCollectFlightCount++;
        }

        public void CompleteCollectFlight()
        {
            activeCollectFlightCount = Mathf.Max(0, activeCollectFlightCount - 1);
        }

        public Vector3 GetCollectTargetPosition()
        {
            if (model == null || model.Capacity <= 0)
            {
                return transform.position;
            }

            int slotIndex = Mathf.Clamp(model.FilledAmount - 1, 0, model.Capacity - 1);
            return GetCollectTargetPosition(slotIndex);
        }

        public Vector3 GetCollectTargetPosition(int slotIndex)
        {
            if (model == null || model.Capacity <= 0)
            {
                return transform.position;
            }

            int clampedSlotIndex = Mathf.Clamp(slotIndex, 0, model.Capacity - 1);
            Vector2 halfSize = GetCollectAreaHalfSize();
            GetCollectGrid(model.Capacity, halfSize, out int columns, out int rows);
            int row = clampedSlotIndex / columns;
            int column = clampedSlotIndex % columns;
            float x = GetGridOffset(column, columns, halfSize.x);
            float z = GetGridOffset(row, rows, halfSize.y);

            return transform.position
                + transform.right * x
                + transform.forward * z
                + transform.up * CollectTargetHeight;
        }

        public void MoveToBelt()
        {
            isFlyingToConveyor = false;
            isActiveOnBoxConveyor = false;
            isActiveOnMainBelt = true;
            conveyorSlotIndex = -1;
            beltDistance = 0f;

            AttachToRuntimeParent(beltParent);

            if (model != null && model.IsHidden)
            {
                model.RevealColor();
            }

            RefreshPresentation();
            smoothedRotation = beltPath.GetRotationAtDistance(beltDistance);
            UpdateMainBeltTransform(true);
            UpdateProgressText();
        }

        public void BoardOnBoxConveyor(int slotIndex, float slotDistance)
        {
            isFlyingToConveyor = false;
            isActiveOnMainBelt = false;
            isActiveOnBoxConveyor = true;
            conveyorSlotIndex = slotIndex;
            beltDistance = slotDistance;

            AttachToRuntimeParent(boxConveyorParent);

            RefreshPresentation();
            UpdateBoxConveyorTransform();
            UpdateProgressText();
        }

        public void SetBeltDistance(float distance)
        {
            beltDistance = distance;
        }

        public void FlyToConveyorTarget(Func<Vector3> getTargetPosition, Action onComplete)
        {
            if (flyCoroutine != null)
            {
                StopCoroutine(flyCoroutine);
            }

            isActiveOnMainBelt = false;
            isActiveOnBoxConveyor = false;
            conveyorSlotIndex = -1;
            UpdateProgressText();
            flyCoroutine = StartCoroutine(FlyToConveyorRoutine(
                getTargetPosition,
                GameConstants.BoxFlyToConveyorDuration,
                GameConstants.BoxFlyToConveyorArcHeight,
                onComplete));
        }

        private IEnumerator FlyToConveyorRoutine(
            Func<Vector3> getTargetPosition,
            float duration,
            float arcHeight,
            Action onComplete)
        {
            isFlyingToConveyor = true;
            ReparentToConveyorForFlight();

            Vector3 startPosition = transform.position;
            Quaternion startRotation = transform.rotation;
            Vector3 startScale = transform.localScale;
            Vector3 targetScale = Vector3.one;
            float elapsed = 0f;
            float safeDuration = Mathf.Max(0.01f, duration);
            const float PeakScaleBoost = 0.12f;
            const float TakeOffPitch = -16f;
            const float LandingPitch = 8f;
            const float RollAngle = 10f;
            const float TakeOffEndTime = 0.25f;
            const float LandingStartTime = 0.82f;

            while (elapsed < safeDuration)
            {
                elapsed += Time.deltaTime;
                float normalizedTime = Mathf.Clamp01(elapsed / safeDuration);
                float smoothTime = normalizedTime * normalizedTime * normalizedTime
                    * (normalizedTime * (6f * normalizedTime - 15f) + 10f);
                float takeOffLift = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(normalizedTime / TakeOffEndTime));
                float landingLift = 1f - Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.Clamp01((normalizedTime - LandingStartTime) / (1f - LandingStartTime)));
                float arcTime = Mathf.Min(takeOffLift, landingLift);
                Vector3 currentTarget = getTargetPosition();
                Vector3 flatPosition = Vector3.Lerp(startPosition, currentTarget, smoothTime);
                float arcOffset = arcHeight * arcTime;
                float pitchAngle = Mathf.Lerp(TakeOffPitch, LandingPitch, smoothTime) * arcTime;
                float rollAngle = Mathf.Sin(normalizedTime * Mathf.PI * 2f) * RollAngle * arcTime;
                Quaternion flightRotation = startRotation
                    * Quaternion.AngleAxis(pitchAngle, Vector3.right)
                    * Quaternion.AngleAxis(rollAngle, Vector3.forward);
                Vector3 baseScale = Vector3.Lerp(startScale, targetScale, smoothTime);
                float scaleBoost = 1f + PeakScaleBoost * arcTime;
                transform.SetPositionAndRotation(
                    flatPosition + Vector3.up * arcOffset,
                    flightRotation);
                transform.localScale = baseScale * scaleBoost;
                yield return null;
            }

            Vector3 landingTarget = getTargetPosition();
            transform.SetPositionAndRotation(landingTarget, startRotation);
            transform.localScale = targetScale;
            isFlyingToConveyor = false;
            flyCoroutine = null;
            onComplete?.Invoke();
        }

        private void LateUpdate()
        {
            if (isActiveOnBoxConveyor)
            {
                UpdateBoxConveyorTransform();
                return;
            }

            if (!isActiveOnMainBelt)
            {
                return;
            }

            UpdateMainBeltTransform(false);
        }

        public void HideCompleted()
        {
            if (flyCoroutine != null)
            {
                StopCoroutine(flyCoroutine);
                flyCoroutine = null;
            }

            isFlyingToConveyor = false;
            isActiveOnMainBelt = false;
            isActiveOnBoxConveyor = false;
            conveyorSlotIndex = -1;
            activeCollectFlightCount = 0;
            UpdateProgressText();

            if (completionCoroutine != null)
            {
                StopCoroutine(completionCoroutine);
            }

            completionCoroutine = StartCoroutine(CompleteAndHideRoutine());
        }

        private IEnumerator CompleteAndHideRoutine()
        {
            PlayCompletionParticle();

            Vector3 startPosition = transform.position;
            Quaternion startRotation = transform.rotation;
            Vector3 startScale = transform.localScale;
            float elapsed = 0f;

            while (elapsed < CompletionFlyDuration)
            {
                elapsed += Time.deltaTime;
                float normalizedTime = Mathf.Clamp01(elapsed / CompletionFlyDuration);
                float easeOut = 1f - Mathf.Pow(1f - normalizedTime, 3f);
                float spinAngle = 360f * CompletionSpinTurns * easeOut;
                float popScale = 1f + 0.12f * Mathf.Sin(normalizedTime * Mathf.PI);
                float shrinkScale = Mathf.Lerp(1f, CompletionScaleShrink, normalizedTime * normalizedTime);

                transform.SetPositionAndRotation(
                    startPosition + Vector3.up * (CompletionFlyHeight * easeOut),
                    startRotation * Quaternion.AngleAxis(spinAngle, Vector3.up));
                transform.localScale = startScale * popScale * shrinkScale;
                yield return null;
            }

            completionCoroutine = null;
            gameObject.SetActive(false);
            transform.localScale = startScale;
        }

        private void PlayCompletionParticle()
        {
            if (completionParticleEffect == null)
            {
                return;
            }
            var tf =  transform;
            ParticleSystem particleInstance = Instantiate(
                completionParticleEffect,
                tf.position + new Vector3(0,5,0.5f),
                Quaternion.identity);
            particleInstance.gameObject.SetActive(true);
            particleInstance.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            particleInstance.Play(true);

            ParticleSystem.MainModule mainModule = particleInstance.main;
            float destroyDelay = mainModule.duration + mainModule.startLifetime.constantMax;
            Destroy(particleInstance.gameObject, destroyDelay);
        }

        private void ApplyColor(Color color)
        {
            if (meshRenderer == null)
            {
                return;
            }

            if (propertyBlock == null)
            {
                propertyBlock = new MaterialPropertyBlock();
            }

            meshRenderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(BaseColorId, color);
            propertyBlock.SetColor(ColorId, color);
            meshRenderer.SetPropertyBlock(propertyBlock);
        }

        private void ApplyVisualProfile(BoxVisualProfile visualProfile, Color fallbackColor)
        {
            if (meshRenderer == null)
            {
                return;
            }

            if (propertyBlock == null)
            {
                propertyBlock = new MaterialPropertyBlock();
            }

            Color tintColor = visualProfile != null ? visualProfile.TintColor : fallbackColor;
            Texture2D baseTexture = visualProfile != null ? visualProfile.BaseTexture : null;
            meshRenderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor(BaseColorId, tintColor);
            propertyBlock.SetColor(ColorId, tintColor);
            propertyBlock.SetTexture(BaseMapId, baseTexture);
            propertyBlock.SetTexture(MainTexId, baseTexture);
            meshRenderer.SetPropertyBlock(propertyBlock);
        }

        private void UpdateFillIndicator()
        {
            if (fillIndicator == null || model == null || model.Capacity <= 0)
            {
                return;
            }

            float fillRatio = (float)model.FilledAmount / model.Capacity;
            fillIndicator.localScale = new Vector3(
                defaultFillScale.x,
                defaultFillScale.y * fillRatio,
                defaultFillScale.z);
        }

        private void UpdateProgressText()
        {
            if (progressText == null)
            {
                return;
            }

            bool shouldShow = isActiveOnBoxConveyor && model != null && model.Capacity > 0;
            progressText.gameObject.SetActive(shouldShow);

            if (!shouldShow)
            {
                return;
            }

            float fillRatio = Mathf.Clamp01((float)model.FilledAmount / model.Capacity);
            int percent = Mathf.Clamp(Mathf.RoundToInt(fillRatio * 100f), 0, 100);
            progressText.text = $"{percent}%";
        }



        private void UpdateMainBeltTransform(bool snapRotation)
        {
            BeltFollowerTransformUtility.ApplyPathTransform(
                transform,
                beltPath,
                beltDistance,
                ref smoothedRotation,
                Time.deltaTime,
                snapRotation);
        }

        private void UpdateBoxConveyorTransform()
        {
            BeltFollowerTransformUtility.ApplyPathPositionOnly(
                transform,
                boxConveyorPath,
                beltDistance);
        }

        private void AttachToRuntimeParent(Transform targetParent)
        {
            if (targetParent == null)
            {
                return;
            }

            transform.SetParent(targetParent, true);
            transform.localScale = Vector3.one;
        }

        private void ReparentToConveyorForFlight()
        {
            if (boxConveyorParent == null)
            {
                return;
            }

            Vector3 worldPosition = transform.position;
            Quaternion worldRotation = transform.rotation;
            Vector3 worldScale = transform.lossyScale;
            transform.SetParent(boxConveyorParent, true);
            transform.SetPositionAndRotation(worldPosition, worldRotation);
            transform.localScale = DivideVector3(worldScale, boxConveyorParent.lossyScale);
        }

        private static Vector3 DivideVector3(Vector3 numerator, Vector3 denominator)
        {
            return new Vector3(
                SafeDivide(numerator.x, denominator.x),
                SafeDivide(numerator.y, denominator.y),
                SafeDivide(numerator.z, denominator.z));
        }

        private Vector2 GetCollectAreaHalfSize()
        {
            if (boxCollider != null)
            {
                Vector3 colliderSize = boxCollider.size;
                float colliderHalfX = Mathf.Max(
                    0.05f,
                    (colliderSize.x * Mathf.Abs(transform.lossyScale.x) * 0.5f) - CollectAreaInset);
                float colliderHalfZ = Mathf.Max(
                    0.05f,
                    (colliderSize.z * Mathf.Abs(transform.lossyScale.z) * 0.5f) - CollectAreaInset);
                return new Vector2(colliderHalfX, colliderHalfZ);
            }

            if (meshRenderer == null)
            {
                return Vector2.one * CollectTargetFallbackHalfSize;
            }

            Bounds bounds = meshRenderer.bounds;
            Vector3 size = bounds.size;
            float halfX = Mathf.Max(0.05f, (size.x * 0.5f) - CollectAreaInset);
            float halfZ = Mathf.Max(0.05f, (size.z * 0.5f) - CollectAreaInset);
            return new Vector2(halfX, halfZ);
        }

        private static void GetCollectGrid(int capacity, Vector2 halfSize, out int columns, out int rows)
        {
            int safeCapacity = Mathf.Max(1, capacity);
            float aspectRatio = Mathf.Max(0.1f, halfSize.x / Mathf.Max(0.01f, halfSize.y));
            columns = Mathf.CeilToInt(Mathf.Sqrt(safeCapacity * aspectRatio));
            columns = Mathf.Clamp(columns, 1, safeCapacity);
            rows = Mathf.CeilToInt(safeCapacity / (float)columns);
        }

        private static float GetGridOffset(int index, int count, float halfSize)
        {
            if (count <= 1)
            {
                return 0f;
            }

            return Mathf.Lerp(-halfSize, halfSize, (index + 0.5f) / count);
        }

        private static float SafeDivide(float numerator, float denominator)
        {
            return Mathf.Abs(denominator) > Mathf.Epsilon
                ? numerator / denominator
                : numerator;
        }

    }
}
