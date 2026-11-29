using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
using VRRangeAcademy.Player;
using VRRangeAcademy.Assembly;

namespace VRRangeAcademy.UI
{
    /// <summary>
    /// Provee un rayo láser visual e interactivo para interactuar con la interfaz espacial en VR (Meta Quest 3)
    /// y en el Editor de Unity mediante teclado y ratón.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class VRRaycastPointer : MonoBehaviour
    {
        [Header("Ray Settings")]
        [SerializeField] private float defaultLength = 5.0f;
        [SerializeField] private LayerMask raycastLayerMask = ~0;
        [SerializeField] private Color normalColor = new Color(0.18f, 0.64f, 1.0f, 0.75f);
        [SerializeField] private Color hoverColor = new Color(0.2f, 1.0f, 0.6f, 0.95f);
        [SerializeField] private Color clickColor = new Color(1.0f, 0.85f, 0.2f, 1.0f);

        [Header("Reticle Visual")]
        [SerializeField] private bool showReticle = true;
        [SerializeField] private float reticleSize = 0.018f;

        [Header("Referencias")]
        [SerializeField] private VRControllerTracker controllerTracker;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip clickAudioClip;

        private LineRenderer lineRenderer;
        private GameObject reticleObj;
        private Renderer reticleRenderer;
        private Material lineMat;
        private Material reticleMat;

        private Button hoveredButton = null;
        private AssemblyPiece hoveredPiece = null;
        private bool wasTriggerPressed = false;
        private float lastClickTime = 0f;

        public AssemblyPiece HoveredPiece => hoveredPiece;
        public Ray CurrentAimRay { get; private set; }

        private void Awake()
        {
            lineRenderer = GetComponent<LineRenderer>();
            lineRenderer.useWorldSpace = true;
            lineRenderer.startWidth = 0.005f;
            lineRenderer.endWidth = 0.002f;
            lineRenderer.positionCount = 2;

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            lineMat = new Material(unlitShader);
            lineMat.color = normalColor;
            if (lineMat.HasProperty("_BaseColor")) lineMat.SetColor("_BaseColor", normalColor);
            lineRenderer.material = lineMat;

            if (controllerTracker == null)
            {
                controllerTracker = GetComponent<VRControllerTracker>() ?? GetComponentInParent<VRControllerTracker>();
            }

            if (audioSource == null)
            {
                audioSource = GetComponent<AudioSource>();
                if (audioSource == null)
                {
                    audioSource = gameObject.AddComponent<AudioSource>();
                    audioSource.playOnAwake = false;
                    audioSource.spatialBlend = 0.3f;
                }
            }

            CreateReticle(unlitShader);
        }

        private void CreateReticle(Shader shader)
        {
            if (!showReticle) return;

            reticleObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            reticleObj.name = "VR_Pointer_Reticle";
            reticleObj.transform.localScale = Vector3.one * reticleSize;

            // Eliminar collider de la retícula para que no interfiera con los raycasts
            var col = reticleObj.GetComponent<Collider>();
            if (col != null) Destroy(col);

            reticleMat = new Material(shader);
            reticleMat.color = normalColor;
            if (reticleMat.HasProperty("_BaseColor")) reticleMat.SetColor("_BaseColor", normalColor);
            reticleRenderer = reticleObj.GetComponent<Renderer>();
            reticleRenderer.material = reticleMat;
        }

        private void OnDestroy()
        {
            if (reticleObj != null)
            {
                Destroy(reticleObj);
            }
        }

        private void OnDisable()
        {
            if (reticleObj != null) reticleObj.SetActive(false);
            if (lineRenderer != null) lineRenderer.enabled = false;
        }

        private void OnEnable()
        {
            if (lineRenderer != null) lineRenderer.enabled = true;
            if (reticleObj != null) reticleObj.SetActive(true);
        }

        private void Update()
        {
            Ray ray = controllerTracker != null
                ? controllerTracker.GetAimRay()
                : new Ray(transform.position, transform.forward);
            CurrentAimRay = ray;

            Vector3 endPos = ray.origin + ray.direction * defaultLength;
            Vector3 hitNormal = Vector3.zero;
            bool hitSomething = false;
            Button hitButton = null;
            AssemblyPiece hitPiece = null;
            bool ignoreSnapped = WeaponAssemblyManager.Instance != null &&
                                 WeaponAssemblyManager.Instance.currentMode == WorkbenchMode.Assembly;

            if (Physics.Raycast(ray, out RaycastHit hit, defaultLength, raycastLayerMask))
            {
                endPos = hit.point;
                hitNormal = hit.normal;
                hitSomething = true;
                hitButton = hit.collider.GetComponentInParent<Button>();

                // Si no tiene BoxCollider directo pero es un Canvas con GraphicRaycaster, buscar en UI
                if (hitButton == null)
                {
                    var parentSelectable = hit.collider.GetComponentInParent<Selectable>();
                    if (parentSelectable is Button b) hitButton = b;
                }

                if (hitButton == null)
                {
                    var candidate = hit.collider.GetComponentInParent<AssemblyPiece>();
                    if (candidate != null && (!ignoreSnapped || !candidate.IsSnapped))
                    {
                        hitPiece = candidate;
                    }
                }
            }

            // Si el raycast fino no detectó una pieza pero apuntamos hacia la mesa,
            // un SphereCastAll cónico (radio 15cm) atraviesa colisionadores decorativos y busca piezas
            if (hitButton == null && hitPiece == null)
            {
                RaycastHit[] sHits = Physics.SphereCastAll(ray, 0.15f, defaultLength, raycastLayerMask);
                float bestDist = float.MaxValue;
                for (int i = 0; i < sHits.Length; i++)
                {
                    var p = sHits[i].collider.GetComponentInParent<AssemblyPiece>();
                    if (p != null && (!ignoreSnapped || !p.IsSnapped) && sHits[i].distance < bestDist)
                    {
                        bestDist = sHits[i].distance;
                        hitPiece = p;
                        endPos = sHits[i].point;
                        hitNormal = sHits[i].normal;
                        hitSomething = true;
                    }
                }
            }

            // Actualizar estado de hover
            bool isHovering = (hitButton != null && hitButton.interactable) || (hitPiece != null);
            if (hitButton != hoveredButton || hitPiece != hoveredPiece)
            {
                hoveredButton = hitButton;
                hoveredPiece = hitPiece;
                if (isHovering)
                {
                    TriggerHaptic(0.35f, 0.05f);
                }
            }

            // Detección de clic sobre botones UI (el agarre continuo de piezas lo gestiona AssemblyPlayerController)
            bool isTriggerDown = CheckClickInput();
            bool justClicked = isTriggerDown && !wasTriggerPressed;
            wasTriggerPressed = isTriggerDown;

            Color currentColor = normalColor;
            if (isHovering)
            {
                currentColor = isTriggerDown ? clickColor : hoverColor;

                if (justClicked && hoveredButton != null && hoveredButton.interactable && Time.time - lastClickTime > 0.20f)
                {
                    lastClickTime = Time.time;
                    ExecuteButtonClick(hoveredButton);
                }
            }

            // Actualizar visuales del láser y retícula desde el origen/dirección Aim Pose
            lineRenderer.SetPosition(0, ray.origin);
            lineRenderer.SetPosition(1, endPos);
            SetLaserColor(currentColor);

            if (reticleObj != null)
            {
                reticleObj.SetActive(hitSomething);
                if (hitSomething)
                {
                    reticleObj.transform.position = endPos - ray.direction * 0.005f;
                    reticleObj.transform.rotation = Quaternion.LookRotation(hitNormal != Vector3.zero ? hitNormal : -ray.direction);
                    reticleMat.color = currentColor;
                    if (reticleMat.HasProperty("_BaseColor")) reticleMat.SetColor("_BaseColor", currentColor);
                }
            }
        }

        private bool CheckClickInput()
        {
            XRNode node = controllerTracker != null ? controllerTracker.HandNode : XRNode.RightHand;

            // 1. VR Controller Tracker asociado exclusivamente a este puntero
            if (controllerTracker != null)
            {
                if (controllerTracker.IsTriggerPressed(0.35f) ||
                    controllerTracker.IsPrimaryButtonPressed() ||
                    controllerTracker.IsSecondaryButtonPressed() ||
                    controllerTracker.IsGripPressed(0.65f))
                {
                    return true;
                }
            }

            // 2. New Input System XRController (solo la mano correspondiente a este puntero)
#if ENABLE_INPUT_SYSTEM
            var ctrl = (node == XRNode.LeftHand) ? UnityEngine.InputSystem.XR.XRController.leftHand : UnityEngine.InputSystem.XR.XRController.rightHand;
            if (ctrl != null)
            {
                var trig = ctrl.GetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
                if (trig != null && trig.ReadValue() > 0.35f) return true;
                var trigBtn = ctrl.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("triggerPressed");
                if (trigBtn != null && trigBtn.isPressed) return true;
                var prim = ctrl.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton");
                if (prim != null && prim.isPressed) return true;
                var sec = ctrl.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("secondaryButton");
                if (sec != null && sec.isPressed) return true;
                var grip = ctrl.GetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("grip");
                if (grip != null && grip.ReadValue() > 0.65f) return true;
            }
#endif

            // 3. OpenXR InputDevices directo (solo este nodo)
            var dev = InputDevices.GetDeviceAtXRNode(node);
            if (dev.isValid)
            {
                if (dev.TryGetFeatureValue(CommonUsages.trigger, out float trig) && trig > 0.35f) return true;
                if (dev.TryGetFeatureValue(CommonUsages.triggerButton, out bool tb) && tb) return true;
                if (dev.TryGetFeatureValue(CommonUsages.primaryButton, out bool aBtn) && aBtn) return true;
                if (dev.TryGetFeatureValue(CommonUsages.secondaryButton, out bool bBtn) && bBtn) return true;
                if (dev.TryGetFeatureValue(CommonUsages.grip, out float grp) && grp > 0.65f) return true;
            }

            // 4. Fallback Teclado / Ratón (solo en modo PC Desktop, nunca cuando hay visor/simulador VR activo)
            if (!DesktopPlayerController.IsVRPresent())
            {
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.Mouse.current != null && UnityEngine.InputSystem.Mouse.current.leftButton.isPressed) return true;
                if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.eKey.isPressed) return true;
                if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.spaceKey.isPressed) return true;
#else
                if (Input.GetMouseButton(0) || Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.Space)) return true;
#endif
            }

            return false;
        }

        private void ExecuteButtonClick(Button btn)
        {
            Debug.Log($"[VRRaycastPointer] Click ejecutado sobre botón UI: '{btn.gameObject.name}'");
            TriggerHaptic(0.7f, 0.1f);

            if (audioSource != null)
            {
                if (clickAudioClip != null)
                {
                    audioSource.PlayOneShot(clickAudioClip, 0.8f);
                }
                else
                {
                    audioSource.PlayOneShot(CreateClickBeep());
                }
            }

            btn.onClick.Invoke();
        }

        private AudioClip CreateClickBeep()
        {
            int sampleRate = 44100;
            float freq = 880;
            AudioClip clip = AudioClip.Create("PointerBeep", sampleRate / 12, 1, sampleRate, false);
            float[] data = new float[sampleRate / 12];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = Mathf.Sin(2 * Mathf.PI * freq * i / sampleRate) * Mathf.Exp(-7f * i / data.Length);
            }
            clip.SetData(data, 0);
            return clip;
        }

        private void TriggerHaptic(float amplitude, float duration)
        {
            if (controllerTracker != null && controllerTracker.IsTracked)
            {
                controllerTracker.SendHaptic(amplitude, duration);
                return;
            }

            XRNode node = controllerTracker != null ? controllerTracker.HandNode : XRNode.RightHand;
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (device.isValid)
            {
                device.SendHapticImpulse(0, amplitude, duration);
            }
        }

        private void SetLaserColor(Color color)
        {
            lineMat.color = color;
            if (lineMat.HasProperty("_BaseColor")) lineMat.SetColor("_BaseColor", color);
            lineRenderer.startColor = color;
            lineRenderer.endColor = new Color(color.r, color.g, color.b, color.a * 0.4f);
        }
    }
}
