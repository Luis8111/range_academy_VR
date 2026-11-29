using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.InputSystem.Controls;
#endif

namespace VRRangeAcademy.Player
{
    /// <summary>
    /// Gestiona el seguimiento 6DoF y lectura de entradas para los mandos Meta Quest 3 (Touch Plus)
    /// o cualquier controlador compatible con OpenXR y New Input System.
    /// Soporta tanto el nuevo Input System como el puente de InputDevices.
    /// </summary>
    public class VRControllerTracker : MonoBehaviour
    {
        [Header("Configuración del Nodo XR")]
        [SerializeField] private XRNode xrNode = XRNode.RightHand;

        [Header("Calibración y Desplazamiento")]
        [SerializeField] private Vector3 trackingPositionOffset = Vector3.zero;
        [SerializeField] private Vector3 trackingEulerOffset = Vector3.zero;

        [Header("Visuales y Fallback")]
        [SerializeField] private GameObject visualModel;
        [SerializeField] private Vector3 fallbackLocalPosition = new Vector3(0.22f, 1.25f, 0.45f);
        [SerializeField] private Vector3 fallbackLocalEulerAngles = new Vector3(10f, 0f, 0f);

        [Header("Estado")]
        [SerializeField] private bool isTracked = false;

        private UnityEngine.XR.InputDevice targetDevice; // explicit namespace to avoid ambiguity with UnityEngine.InputSystem.InputDevice
        private bool wasTriggerPressed = false;
        private bool wasPrimaryPressed = false;
        private bool wasSecondaryPressed = false;

        private UnityEngine.SpatialTracking.TrackedPoseDriver trackedPoseDriver;
#if ENABLE_INPUT_SYSTEM
        private InputAction pointerPosAction;
        private InputAction pointerRotAction;
        private XRNode boundPointerNode = (XRNode)(-1);
#endif

        public XRNode HandNode => xrNode;
        public bool IsTracked => isTracked;

        public void SetNode(XRNode node, Vector3 fallbackPos, Vector3 fallbackRot)
        {
            xrNode = node;
            fallbackLocalPosition = fallbackPos;
            fallbackLocalEulerAngles = fallbackRot;
#if ENABLE_INPUT_SYSTEM
            EnsurePointerActions();
#endif
        }

        private void Awake()
        {
            trackedPoseDriver = GetComponent<UnityEngine.SpatialTracking.TrackedPoseDriver>();
            if (trackedPoseDriver == null)
            {
                trackedPoseDriver = gameObject.AddComponent<UnityEngine.SpatialTracking.TrackedPoseDriver>();
                var pose = (xrNode == XRNode.LeftHand)
                    ? UnityEngine.SpatialTracking.TrackedPoseDriver.TrackedPose.LeftPose
                    : UnityEngine.SpatialTracking.TrackedPoseDriver.TrackedPose.RightPose;
                trackedPoseDriver.SetPoseSource(UnityEngine.SpatialTracking.TrackedPoseDriver.DeviceType.GenericXRController, pose);
                trackedPoseDriver.trackingType = UnityEngine.SpatialTracking.TrackedPoseDriver.TrackingType.RotationAndPosition;
            }

            if (visualModel == null && transform.childCount > 0)
            {
                visualModel = transform.GetChild(0).gameObject;
            }

#if ENABLE_INPUT_SYSTEM
            EnsurePointerActions();
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private void OnEnable()
        {
            EnsurePointerActions();
            pointerPosAction?.Enable();
            pointerRotAction?.Enable();
        }

        private void OnDisable()
        {
            pointerPosAction?.Disable();
            pointerRotAction?.Disable();
        }

        private void OnDestroy()
        {
            DisposePointerActions();
        }

        private void EnsurePointerActions()
        {
            if (boundPointerNode == xrNode && pointerPosAction != null && pointerRotAction != null)
                return;

            DisposePointerActions();
            boundPointerNode = xrNode;

            string handTag = (xrNode == XRNode.LeftHand) ? "{LeftHand}" : "{RightHand}";
            pointerPosAction = new InputAction(
                $"AimPos_{xrNode}",
                InputActionType.Value,
                $"<XRController>{handTag}/pointerPosition",
                expectedControlType: "Vector3"
            );
            pointerRotAction = new InputAction(
                $"AimRot_{xrNode}",
                InputActionType.Value,
                $"<XRController>{handTag}/pointerRotation",
                expectedControlType: "Quaternion"
            );

            if (isActiveAndEnabled)
            {
                pointerPosAction.Enable();
                pointerRotAction.Enable();
            }
        }

        private void DisposePointerActions()
        {
            if (pointerPosAction != null)
            {
                pointerPosAction.Disable();
                pointerPosAction.Dispose();
                pointerPosAction = null;
            }
            if (pointerRotAction != null)
            {
                pointerRotAction.Disable();
                pointerRotAction.Dispose();
                pointerRotAction = null;
            }
        }
#endif

        /// <summary>
        /// Devuelve el rayo de puntería (OpenXR Aim Pose) en coordenadas del mundo.
        /// En Meta Quest 3 / Touch Plus evita usar la rotación Grip (que apunta ~45° hacia arriba).
        /// </summary>
        public Ray GetAimRay()
        {
            TryGetAimPose(out Vector3 origin, out Vector3 forward);
            return new Ray(origin, forward);
        }

        public bool TryGetAimPose(out Vector3 worldOrigin, out Vector3 worldForward)
        {
#if ENABLE_INPUT_SYSTEM
            EnsurePointerActions();
            if (pointerRotAction != null && pointerRotAction.enabled && pointerRotAction.activeControl != null)
            {
                Quaternion localAimRot = pointerRotAction.ReadValue<Quaternion>();
                if (IsValidRotation(localAimRot))
                {
                    Transform rig = transform.parent;
                    Vector3 origin = transform.position;

                    if (pointerPosAction != null && pointerPosAction.enabled && pointerPosAction.activeControl != null)
                    {
                        Vector3 localAimPos = pointerPosAction.ReadValue<Vector3>();
                        if (localAimPos.sqrMagnitude > 0.0001f)
                        {
                            origin = rig != null
                                ? rig.TransformPoint(localAimPos + trackingPositionOffset)
                                : (localAimPos + trackingPositionOffset);
                        }
                    }

                    Quaternion worldRot = rig != null ? rig.rotation * localAimRot : localAimRot;
                    if (trackingEulerOffset != Vector3.zero)
                    {
                        worldRot *= Quaternion.Euler(trackingEulerOffset);
                    }

                    worldOrigin = origin;
                    worldForward = (worldRot * Vector3.forward).normalized;
                    return true;
                }
            }
#endif
            worldOrigin = transform.position;
            if (isTracked)
            {
                // Fallback si no hay Aim Pose reportado pero el mando VR sí está trackeado en Grip Pose
                worldForward = (transform.rotation * Quaternion.Euler(45f, 0f, 0f)) * Vector3.forward;
            }
            else
            {
                worldForward = transform.forward;
            }
            return false;
        }

        private static bool IsValidRotation(Quaternion q)
        {
            return (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w) > 0.0001f;
        }

        private void Update()
        {
            UpdateDeviceTracking();
        }

        private void UpdateDeviceTracking()
        {
            bool gotTracking = false;
            Vector3 pos = Vector3.zero;
            Quaternion rot = Quaternion.identity;

            // 1. Si TrackedPoseDriver está presente y habilitado, dejamos que maneje la pose directamente
            if (trackedPoseDriver != null && trackedPoseDriver.enabled)
            {
                // Comprobamos si el transform se está actualizando
                if (transform.localPosition != Vector3.zero && transform.localPosition != fallbackLocalPosition)
                {
                    gotTracking = true;
                }
            }

            // 2. Consulta mediante UnityEngine.XR.InputDevices (OpenXR bridge)
            targetDevice = InputDevices.GetDeviceAtXRNode(xrNode);
            if (targetDevice.isValid)
            {
                bool gotPos = targetDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 devicePos);
                bool gotRot = targetDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion deviceRot);

                if (gotPos && gotRot)
                {
                    pos = devicePos;
                    rot = deviceRot;
                    gotTracking = true;
                }
            }

#if ENABLE_INPUT_SYSTEM
            // 3. Consulta mediante New Input System XRController (Meta Quest 3 Touch Plus nativo)
            if (!gotTracking)
            {
                var inputController = (xrNode == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
                if (inputController != null && inputController.added)
                {
                    if (inputController.devicePosition != null && inputController.deviceRotation != null)
                    {
                        Vector3 isPos = inputController.devicePosition.ReadValue();
                        Quaternion isRot = inputController.deviceRotation.ReadValue();

                        if (isPos.sqrMagnitude > 0.0001f || Quaternion.Angle(isRot, Quaternion.identity) > 0.01f)
                        {
                            pos = isPos;
                            rot = isRot;
                            gotTracking = true;
                        }
                    }
                }
            }
#endif

            if (gotTracking)
            {
                isTracked = true;

                // Solo aplicamos la pose si no hay TrackedPoseDriver aplicándola automáticamente
                if (trackedPoseDriver == null || !trackedPoseDriver.enabled)
                {
                    transform.localPosition = pos + trackingPositionOffset;
                    if (trackingEulerOffset != Vector3.zero)
                    {
                        transform.localRotation = rot * Quaternion.Euler(trackingEulerOffset);
                    }
                    else
                    {
                        transform.localRotation = rot;
                    }
                }

                if (visualModel != null && !visualModel.activeSelf)
                {
                    visualModel.SetActive(true);
                }
                return;
            }

            // Modo Fallback (Editor sin visor o mando apagado)
            isTracked = false;
            if (transform.localPosition == Vector3.zero)
            {
                transform.localPosition = fallbackLocalPosition;
                transform.localRotation = Quaternion.Euler(fallbackLocalEulerAngles);
            }
        }

        #region Helpers de Entrada (Input)
        public float GetTrigger()
        {
            if (targetDevice.isValid)
            {
                if (targetDevice.TryGetFeatureValue(CommonUsages.trigger, out float val) && val > 0.05f)
                {
                    return val;
                }
                if (targetDevice.TryGetFeatureValue(CommonUsages.triggerButton, out bool btn) && btn)
                {
                    return 1f;
                }
            }

#if ENABLE_INPUT_SYSTEM
            var ctrl = (xrNode == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
            if (ctrl != null)
            {
                var triggerControl = ctrl.GetChildControl<AxisControl>("trigger");
                if (triggerControl != null)
                {
                    float v = triggerControl.ReadValue();
                    if (v > 0.05f) return v;
                }
                var trigPressed = ctrl.GetChildControl<ButtonControl>("triggerPressed");
                if (trigPressed != null && trigPressed.isPressed) return 1f;
            }
#endif
            return 0f;
        }

        public bool IsTriggerPressed(float threshold = 0.5f)
        {
            return GetTrigger() >= threshold;
        }

        public bool WasTriggerPressedThisFrame(float threshold = 0.5f)
        {
            bool pressed = IsTriggerPressed(threshold);
            bool result = pressed && !wasTriggerPressed;
            wasTriggerPressed = pressed;
            return result;
        }

        public float GetGrip()
        {
            if (targetDevice.isValid)
            {
                if (targetDevice.TryGetFeatureValue(CommonUsages.grip, out float val) && val > 0.05f)
                {
                    return val;
                }
                if (targetDevice.TryGetFeatureValue(CommonUsages.gripButton, out bool btn) && btn)
                {
                    return 1f;
                }
            }

#if ENABLE_INPUT_SYSTEM
            var ctrl = (xrNode == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
            if (ctrl != null)
            {
                var gripControl = ctrl.GetChildControl<AxisControl>("grip");
                if (gripControl != null)
                {
                    float v = gripControl.ReadValue();
                    if (v > 0.05f) return v;
                }
                var gripPressed = ctrl.GetChildControl<ButtonControl>("gripPressed");
                if (gripPressed != null && gripPressed.isPressed) return 1f;
            }
#endif
            return 0f;
        }

        public bool IsGripPressed(float threshold = 0.5f)
        {
            return GetGrip() >= threshold;
        }

        public bool IsPrimaryButtonPressed()
        {
            // Botón 'A' en mano derecha o 'X' en mano izquierda
            if (targetDevice.isValid && targetDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool pressed) && pressed)
            {
                return true;
            }

#if ENABLE_INPUT_SYSTEM
            var ctrl = (xrNode == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
            if (ctrl != null)
            {
                var btn = ctrl.GetChildControl<ButtonControl>("primaryButton");
                if (btn != null && btn.isPressed) return true;
            }
#endif
            return false;
        }

        public bool WasPrimaryButtonPressedThisFrame()
        {
            bool pressed = IsPrimaryButtonPressed();
            bool result = pressed && !wasPrimaryPressed;
            wasPrimaryPressed = pressed;
            return result;
        }

        public bool IsSecondaryButtonPressed()
        {
            // Botón 'B' en mano derecha o 'Y' en mano izquierda
            if (targetDevice.isValid && targetDevice.TryGetFeatureValue(CommonUsages.secondaryButton, out bool pressed) && pressed)
            {
                return true;
            }

#if ENABLE_INPUT_SYSTEM
            var ctrl = (xrNode == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
            if (ctrl != null)
            {
                var btn = ctrl.GetChildControl<ButtonControl>("secondaryButton");
                if (btn != null && btn.isPressed) return true;
            }
#endif
            return false;
        }

        public bool WasSecondaryButtonPressedThisFrame()
        {
            bool pressed = IsSecondaryButtonPressed();
            bool result = pressed && !wasSecondaryPressed;
            wasSecondaryPressed = pressed;
            return result;
        }

        public Vector2 GetThumbstick()
        {
            if (targetDevice.isValid && targetDevice.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 axis) && axis.sqrMagnitude > 0.0001f)
            {
                return axis;
            }

#if ENABLE_INPUT_SYSTEM
            var ctrl = (xrNode == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
            if (ctrl != null)
            {
                var thumb = ctrl.GetChildControl<Vector2Control>("thumbstick") ?? ctrl.GetChildControl<Vector2Control>("primary2DAxis");
                if (thumb != null) return thumb.ReadValue();
            }
#endif
            return Vector2.zero;
        }

        public void SendHaptic(float amplitude = 0.5f, float duration = 0.1f)
        {
            if (targetDevice.isValid)
            {
                targetDevice.SendHapticImpulse(0, amplitude, duration);
            }
#if ENABLE_INPUT_SYSTEM
            else
            {
                var ctrl = (xrNode == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
                if (ctrl is XRControllerWithRumble rumble)
                {
                    rumble.SendImpulse(amplitude, duration);
                }
            }
#endif
        }
        #endregion
    }
}
