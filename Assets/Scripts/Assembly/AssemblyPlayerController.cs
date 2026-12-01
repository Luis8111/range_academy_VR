using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using VRRangeAcademy.Player;

namespace VRRangeAcademy.Assembly
{
    [RequireComponent(typeof(CharacterController))]
    public class AssemblyPlayerController : MonoBehaviour
    {
        [Header("Referencias")]
        [SerializeField] private Camera playerCamera;
        [SerializeField] private Transform leftHandAnchor;
        [SerializeField] private Transform rightHandAnchor;

        [Header("Movimiento (WASD / Thumbstick VR)")]
        [SerializeField] private float moveSpeed = 2.4f;
        [SerializeField] private float sprintMultiplier = 1.5f;
        [SerializeField] private float gravity = 9.81f;
        [SerializeField] private float jumpHeight = 1.1f;

        [Header("Giro (Ratón / Snap Turn VR)")]
        [SerializeField] private float mouseSensitivity = 1.8f;
        [SerializeField] private float minPitch = -75f;
        [SerializeField] private float maxPitch = 80f;
        [SerializeField] private float snapTurnAngle = 45f;

        [Header("Mecánica de Agarre (Pickup & Hold)")]
        [SerializeField] private float maxInteractDistance = 3.5f;
        [SerializeField] private float holdDistance = 0.65f;
        [SerializeField] private LayerMask interactableLayer = ~0;

        [Header("Desktop HUD / Retícula")]
        [SerializeField] private bool showDesktopHUD = true;

        private CharacterController characterController;
        private float pitch = 15f;
        private float yaw = 0f;
        private bool isCursorLocked = true;
        private float verticalVelocity = 0f;
        private bool wasVrJumpPressed = false;
        private Vector3 spawnPosition;
        private float snapTurnCooldown = 0f;

        private AssemblyPiece heldPiece = null;
        private AssemblyPiece hoveredPiece = null;
        private Plane dragPlane;
        private bool wasVrRightGrip = false;
        private bool wasVrLeftGrip = false;
        private bool wasVrToggleModePressed = false;
        private bool wasVrRangeShortcutPressed = false;
        private Transform activeGrabberTransform = null;

        private VRControllerTracker leftTracker;
        private VRControllerTracker rightTracker;
        private VRRangeAcademy.UI.VRRaycastPointer leftPointer;
        private VRRangeAcademy.UI.VRRaycastPointer rightPointer;

        private void Awake()
        {
            spawnPosition = transform.position;
            characterController = GetComponent<CharacterController>();

            if (playerCamera == null)
            {
                playerCamera = GetComponentInChildren<Camera>();
                if (playerCamera == null) playerCamera = Camera.main;
            }

            // Buscar o resolver anclajes de mandos
            if (leftHandAnchor == null)
            {
                leftHandAnchor = transform.Find("LeftHand_OculusTouch") ?? (playerCamera != null ? playerCamera.transform.Find("LeftHand_OculusTouch") : null);
            }
            if (rightHandAnchor == null)
            {
                rightHandAnchor = transform.Find("RightHand_OculusTouch") ?? (playerCamera != null ? playerCamera.transform.Find("RightHand_OculusTouch") : null);
            }

            // RE-PARENT: Los anclajes de mandos VR en OpenXR deben ser hijos del Rig (no de la cámara)
            // para que su posición local coincida con las coordenadas del tracking space de la habitación.
            if (leftHandAnchor != null && leftHandAnchor.parent == playerCamera?.transform)
            {
                leftHandAnchor.SetParent(transform, true);
            }
            if (rightHandAnchor != null && rightHandAnchor.parent == playerCamera?.transform)
            {
                rightHandAnchor.SetParent(transform, true);
            }

            // Adjuntar trackers 6DoF a los mandos
            if (leftHandAnchor != null)
            {
                leftTracker = leftHandAnchor.GetComponent<VRControllerTracker>() ?? leftHandAnchor.gameObject.AddComponent<VRControllerTracker>();
                leftTracker.SetNode(XRNode.LeftHand, new Vector3(-0.24f, 1.25f, 0.42f), new Vector3(15f, -10f, 0f));
                leftPointer = leftHandAnchor.GetComponent<VRRangeAcademy.UI.VRRaycastPointer>();
            }
            if (rightHandAnchor != null)
            {
                rightTracker = rightHandAnchor.GetComponent<VRControllerTracker>() ?? rightHandAnchor.gameObject.AddComponent<VRControllerTracker>();
                rightTracker.SetNode(XRNode.RightHand, new Vector3(0.24f, 1.25f, 0.42f), new Vector3(15f, 10f, 0f));
                rightPointer = rightHandAnchor.GetComponent<VRRangeAcademy.UI.VRRaycastPointer>();
            }

            if (playerCamera != null)
            {
                pitch = playerCamera.transform.localEulerAngles.x;
            }
            yaw = transform.eulerAngles.y;

            // En Quest 3 APK nunca bloquear el cursor para evitar interferencias de eventos táctiles en Android
            if (IsVRPresent())
            {
                SetCursorLock(false);
            }
            else
            {
                // Iniciar bloqueado en PC para jugar directamente
                SetCursorLock(true);
            }
        }

        private void Update()
        {
            HandleCursorToggle();
            SyncCharacterControllerWithVRHead();
            HandleZoneShortcuts();
            HandleLook();
            HandleMovement();
            UpdateVrControllers();
            HandleInteraction();
            UpdateHeldPiecePosition();
            CheckShootingRangeZone();
        }

        /// <summary>
        /// Sincroniza el centro horizontal del CharacterController con la posición real del HMD en roomscale VR.
        /// Evita que el colisionador del jugador quede rezagado en el origen cuando el usuario da pasos físicos,
        /// lo que causaba colisiones fantasma en la zona de spawn y atravesamiento de mesas y paredes.
        /// </summary>
        private void SyncCharacterControllerWithVRHead()
        {
            if (IsVRPresent() && playerCamera != null && characterController != null && characterController.enabled)
            {
                Vector3 camLocal = playerCamera.transform.localPosition;
                characterController.center = new Vector3(camLocal.x, characterController.height * 0.5f, camLocal.z);
            }
        }

        private void HandleZoneShortcuts()
        {
            // Atajos de teclado (PC)
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.xKey.wasPressedThisFrame)
                {
                    var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
                    if (mgr != null)
                    {
                        if (transform.position.x > 1.6f) mgr.OnNextWeaponClicked();
                        else mgr.ToggleWorkbenchMode();
                    }
                }

                if (Keyboard.current.tKey.wasPressedThisFrame)
                {
                    ToggleBetweenWorkbenchAndRange();
                }

                if (Keyboard.current.mKey.wasPressedThisFrame)
                {
                    var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
                    mgr?.ReturnToMainMenu();
                }
            }
#else
            if (Input.GetKeyDown(KeyCode.X))
            {
                var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
                if (mgr != null)
                {
                    if (transform.position.x > 1.6f) mgr.OnNextWeaponClicked();
                    else mgr.ToggleWorkbenchMode();
                }
            }
            if (Input.GetKeyDown(KeyCode.T)) ToggleBetweenWorkbenchAndRange();
            if (Input.GetKeyDown(KeyCode.M))
            {
                var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
                mgr?.ReturnToMainMenu();
            }
#endif

            // Atajos de mandos VR (Meta Quest 3)
            // 1. Botón 'Y' (mano izquierda - secondaryButton): Alternar entre Mesa de Armado y Polígono de Tiro
            bool vrYPressed = leftTracker != null && leftTracker.IsSecondaryButtonPressed();
            if (!vrYPressed)
            {
                var leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                if (leftDevice.isValid && leftDevice.TryGetFeatureValue(CommonUsages.secondaryButton, out bool yVal) && yVal)
                {
                    vrYPressed = true;
                }
            }

            if (vrYPressed && !wasVrRangeShortcutPressed)
            {
                ToggleBetweenWorkbenchAndRange();
            }
            wasVrRangeShortcutPressed = vrYPressed;

            // 2. Retorno al Menú Principal desde VR: Mantener pulsado el botón 'Y' (o presionar joystick izquierdo)
            CheckVrMenuReturn();
        }

        private float vrYHoldTimer = 0f;
        private bool wasLeftStickClickPressed = false;

        private void CheckVrMenuReturn()
        {
            var leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

            // Opción A: Mantener pulsado botón 'Y' durante 1.2 segundos (evita salidas accidentales)
            bool isYDown = (leftTracker != null && leftTracker.IsSecondaryButtonPressed()) ||
                           (leftDevice.isValid && leftDevice.TryGetFeatureValue(CommonUsages.secondaryButton, out bool y) && y);

            if (isYDown)
            {
                vrYHoldTimer += Time.deltaTime;
                if (vrYHoldTimer >= 1.2f)
                {
                    vrYHoldTimer = 0f;
                    TriggerHaptic(XRNode.LeftHand, 0.9f, 0.25f);
                    var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
                    mgr?.ReturnToMainMenu();
                    return;
                }
            }
            else
            {
                vrYHoldTimer = 0f;
            }

            // Opción B: Clic del joystick analógico izquierdo (primary2DAxisClick)
            bool stickClick = false;
            if (leftDevice.isValid && leftDevice.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool sc) && sc)
            {
                stickClick = true;
            }
#if ENABLE_INPUT_SYSTEM
            var leftCtrl = UnityEngine.InputSystem.XR.XRController.leftHand;
            if (leftCtrl != null)
            {
                var thumbClick = leftCtrl.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("thumbstickClicked");
                if (thumbClick != null && thumbClick.isPressed) stickClick = true;
            }
#endif
            if (stickClick && !wasLeftStickClickPressed)
            {
                TriggerHaptic(XRNode.LeftHand, 0.8f, 0.2f);
                var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
                mgr?.ReturnToMainMenu();
            }
            wasLeftStickClickPressed = stickClick;
        }

        private void ToggleBetweenWorkbenchAndRange()
        {
            var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
            if (mgr != null)
            {
                if (transform.position.x < 1.6f)
                {
                    mgr.OnProceedToShootingRange();
                }
                else
                {
                    mgr.OnReturnToWorkbench();
                }
            }
        }

        public static bool IsVRPresent()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return true;
#endif
            if (UnityEngine.XR.Management.XRGeneralSettings.Instance != null &&
                UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager != null &&
                UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager.activeLoader != null)
            {
                return true;
            }

            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            for (int i = 0; i < displays.Count; i++)
            {
                if (displays[i].running) return true;
            }

            return false;
        }

        public void TeleportTo(Vector3 targetPosition, float targetYaw = 0f, float targetPitch = 0f)
        {
            if (characterController != null) characterController.enabled = false;

            transform.position = targetPosition;
            yaw = targetYaw;
            pitch = targetPitch;
            transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);

            if (playerCamera != null && !IsVRPresent())
            {
                playerCamera.transform.localRotation = Quaternion.Euler(targetPitch, 0f, 0f);
            }

            if (characterController != null) characterController.enabled = true;
        }

        private void CheckShootingRangeZone()
        {
            // Si el jugador entra al polígono (X > 1.6), equipar el arma funcional solo si ya completó el ensamble o está en tiro libre
            if (transform.position.x > 1.6f)
            {
                var mgr = Object.FindAnyObjectByType<WeaponAssemblyManager>();
                if (mgr != null && (mgr.IsCompleted || mgr.IsDirectRangeMode))
                {
                    mgr.EquipActiveWeapon();
                }
            }
        }

        private void HandleCursorToggle()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.tabKey.wasPressedThisFrame || Keyboard.current.escapeKey.wasPressedThisFrame)
                {
                    SetCursorLock(!isCursorLocked);
                }
            }
#else
            if (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.Escape))
            {
                SetCursorLock(!isCursorLocked);
            }
#endif
        }

        public void SetCursorLock(bool locked)
        {
            isCursorLocked = locked;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        private void HandleLook()
        {
            // En VR (Meta Quest 3 APK o con visor activo), la cabeza se orienta 100% de forma nativa con el HMD / TrackedPoseDriver.
            // NUNCA aplicar deltas de ratón/táctil a la cámara para evitar inversión de ejes.
            if (IsVRPresent())
            {
                HandleVRSnapTurn();
                return;
            }

            // 1. Control con ratón en PC
#if ENABLE_INPUT_SYSTEM
            bool shouldLook = isCursorLocked || (Mouse.current != null && Mouse.current.rightButton.isPressed);
            if (shouldLook && Mouse.current != null)
            {
                Vector2 delta = Mouse.current.delta.ReadValue();
                yaw += delta.x * mouseSensitivity * 0.1f;
                pitch -= delta.y * mouseSensitivity * 0.1f;
                pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            }
#else
            if (isCursorLocked || Input.GetMouseButton(1))
            {
                yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
                pitch -= Input.GetAxis("Mouse Y") * mouseSensitivity;
                pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            }
#endif

            transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            if (playerCamera != null)
            {
                playerCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }
        }

        private void HandleVRSnapTurn()
        {
            Vector2 rStick = Vector2.zero;
            var rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (rightDevice.isValid && rightDevice.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 axis))
            {
                rStick = axis;
            }
#if ENABLE_INPUT_SYSTEM
            else if (UnityEngine.InputSystem.XR.XRController.rightHand != null)
            {
                var thumb = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.Vector2Control>("thumbstick");
                if (thumb != null) rStick = thumb.ReadValue();
            }
#endif

            if (snapTurnCooldown > 0f) snapTurnCooldown -= Time.deltaTime;

            if (Mathf.Abs(rStick.x) > 0.55f && snapTurnCooldown <= 0f)
            {
                float angle = Mathf.Sign(rStick.x) * snapTurnAngle;
                yaw += angle;
                snapTurnCooldown = 0.28f;
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            }
            else if (Mathf.Abs(rStick.x) < 0.2f)
            {
                snapTurnCooldown = 0f;
            }
        }

        private void HandleMovement()
        {
            Vector2 inputDir = Vector2.zero;
            bool isSprinting = false;

#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed) inputDir.y += 1f;
                if (Keyboard.current.sKey.isPressed) inputDir.y -= 1f;
                if (Keyboard.current.dKey.isPressed) inputDir.x += 1f;
                if (Keyboard.current.aKey.isPressed) inputDir.x -= 1f;
                isSprinting = Keyboard.current.leftShiftKey.isPressed;
            }
#else
            inputDir.x = Input.GetAxisRaw("Horizontal");
            inputDir.y = Input.GetAxisRaw("Vertical");
            isSprinting = Input.GetKey(KeyCode.LeftShift);
#endif

            // Lectura de Thumbstick Izquierdo en Meta Quest 3
            var leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            if (leftDevice.isValid)
            {
                if (leftDevice.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 lStick))
                {
                    if (lStick.sqrMagnitude > 0.04f)
                    {
                        inputDir.x += lStick.x;
                        inputDir.y += lStick.y;
                    }
                }
                if (leftDevice.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool lClick) && lClick)
                {
                    isSprinting = true;
                }
            }
#if ENABLE_INPUT_SYSTEM
            else if (UnityEngine.InputSystem.XR.XRController.leftHand != null)
            {
                var thumb = UnityEngine.InputSystem.XR.XRController.leftHand.GetChildControl<UnityEngine.InputSystem.Controls.Vector2Control>("thumbstick");
                if (thumb != null)
                {
                    Vector2 lStick = thumb.ReadValue();
                    if (lStick.sqrMagnitude > 0.04f)
                    {
                        inputDir.x += lStick.x;
                        inputDir.y += lStick.y;
                    }
                }
            }
#endif

            if (inputDir.sqrMagnitude > 1f) inputDir.Normalize();

            // Orientar movimiento según la dirección de mirada
            Transform orienter = (IsVRPresent() && playerCamera != null) ? playerCamera.transform : transform;
            Vector3 forward = Vector3.ProjectOnPlane(orienter.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(orienter.right, Vector3.up).normalized;
            Vector3 move = forward * inputDir.y + right * inputDir.x;

            float currentSpeed = moveSpeed * (isSprinting ? sprintMultiplier : 1.0f);
            bool isGrounded = characterController.isGrounded;

            if (isGrounded)
            {
                if (verticalVelocity < 0f)
                {
                    verticalVelocity = -2.0f; // Adherencia firme
                }

                if (IsJumpPressed())
                {
                    verticalVelocity = Mathf.Sqrt(jumpHeight * 2f * gravity);
                }
            }
            else
            {
                verticalVelocity -= gravity * Time.deltaTime;
            }

            Vector3 finalMove = move * currentSpeed + Vector3.up * verticalVelocity;
            characterController.Move(finalMove * Time.deltaTime);

            // Resguardo por caída al vacío
            if (transform.position.y < -10f)
            {
                characterController.enabled = false;
                transform.position = spawnPosition;
                characterController.enabled = true;
                verticalVelocity = 0f;
            }
        }

        private bool IsJumpPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) return true;
            if (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame) return true;
#else
            if (Input.GetKeyDown(KeyCode.Space)) return true;
#endif

            // Mandos VR Meta Quest 3 (Botón 'A' en mano derecha)
            var rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            bool vrPressed = false;
            if (rightDevice.isValid && rightDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool primary) && primary)
            {
                vrPressed = true;
            }

            bool vrJump = vrPressed && !wasVrJumpPressed;
            wasVrJumpPressed = vrPressed;
            if (vrJump) return true;

            return false;
        }

        private void UpdateVrControllers()
        {
            var rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            var leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

            // 1. Seguimiento 6DoF de mandos Meta Quest 3 Touch Plus (si no tienen tracker independiente)
            if (rightHandAnchor != null && (rightTracker == null || !rightTracker.IsTracked))
            {
                if (rightDevice.isValid)
                {
                    if (rightDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 rPos))
                        rightHandAnchor.localPosition = rPos;
                    if (rightDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rRot))
                        rightHandAnchor.localRotation = rRot;
                }
            }

            if (leftHandAnchor != null && (leftTracker == null || !leftTracker.IsTracked))
            {
                if (leftDevice.isValid)
                {
                    if (leftDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 lPos))
                        leftHandAnchor.localPosition = lPos;
                    if (leftDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion lRot))
                        leftHandAnchor.localRotation = lRot;
                }
            }

            // 2. Detección de Agarre Continuo con Mandos Quest 3 (Grip lateral)
            bool rightGrip = false;
            if (rightTracker != null)
            {
                rightGrip = rightTracker.IsGripPressed(0.35f);
            }
            else if (rightDevice.isValid)
            {
                if (rightDevice.TryGetFeatureValue(CommonUsages.grip, out float rG)) rightGrip = rG > 0.35f;
            }

            bool leftGrip = false;
            if (leftTracker != null)
            {
                leftGrip = leftTracker.IsGripPressed(0.35f);
            }
            else if (leftDevice.isValid)
            {
                if (leftDevice.TryGetFeatureValue(CommonUsages.grip, out float lG)) leftGrip = lG > 0.35f;
            }

            // Comprobar si la mano derecha tiene un arma de fuego equipada
            var shootCtrl = rightHandAnchor != null ? rightHandAnchor.GetComponentInChildren<Shooting.WeaponShootingController>() : null;
            bool rightHandBusyWithWeapon = shootCtrl != null && shootCtrl.IsHeld;

            // Mano Derecha: Agarre continuo mientras se mantenga presionado Grip (si la mano no tiene un arma)
            if (!rightHandBusyWithWeapon && rightGrip && !wasVrRightGrip && heldPiece == null)
            {
                var piece = FindNearbyOrRaycastPiece(rightHandAnchor, rightPointer);
                if (piece != null)
                {
                    heldPiece = piece;
                    activeGrabberTransform = rightHandAnchor;
                    heldPiece.Grab(rightHandAnchor);
                    TriggerHaptic(XRNode.RightHand, 0.85f, 0.15f);
                }
            }
            else if (!rightGrip && heldPiece != null && activeGrabberTransform == rightHandAnchor)
            {
                heldPiece.Release();
                heldPiece = null;
                activeGrabberTransform = null;
            }

            // Mano Izquierda: Agarre continuo mientras se mantenga presionado Grip / Gatillo
            if (leftGrip && !wasVrLeftGrip && heldPiece == null)
            {
                var piece = FindNearbyOrRaycastPiece(leftHandAnchor, leftPointer);
                if (piece != null)
                {
                    heldPiece = piece;
                    activeGrabberTransform = leftHandAnchor;
                    heldPiece.Grab(leftHandAnchor);
                    TriggerHaptic(XRNode.LeftHand, 0.85f, 0.15f);
                }
            }
            else if (!leftGrip && heldPiece != null && activeGrabberTransform == leftHandAnchor)
            {
                heldPiece.Release();
                heldPiece = null;
                activeGrabberTransform = null;
            }

            wasVrRightGrip = rightGrip;
            wasVrLeftGrip = leftGrip;

            // 3. Botón para alternar modo Armar / Desarmar en mandos VR (Botón 'X' en mano izquierda)
            bool vrToggleMode = leftTracker != null && leftTracker.IsPrimaryButtonPressed();
            if (!vrToggleMode && leftDevice.isValid && leftDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool xBtn) && xBtn)
            {
                vrToggleMode = true;
            }
            if (vrToggleMode && !wasVrToggleModePressed)
            {
                var mgr = WeaponAssemblyManager.Instance;
                if (mgr != null)
                {
                    if (transform.position.x > 1.6f)
                    {
                        mgr.OnNextWeaponClicked();
                    }
                    else
                    {
                        mgr.ToggleWorkbenchMode();
                    }
                }
            }
            wasVrToggleModePressed = vrToggleMode;

            // 4. Botón 'B' en mano derecha para soltar pieza de forma forzada si estuviera atorada
            bool bPressed = (rightTracker != null && rightTracker.IsSecondaryButtonPressed()) ||
                            (rightDevice.isValid && rightDevice.TryGetFeatureValue(CommonUsages.secondaryButton, out bool bBtn) && bBtn);
            if (bPressed && heldPiece != null)
            {
                DropHeldPiece();
            }
        }

        public AssemblyPiece FindNearbyOrRaycastPiece(Transform hand, VRRangeAcademy.UI.VRRaycastPointer pointer = null)
        {
            if (hand == null) return hoveredPiece;

            bool ignoreSnapped = WeaponAssemblyManager.Instance != null &&
                                 WeaponAssemblyManager.Instance.currentMode == WorkbenchMode.Assembly;

            // 1. Proximidad física directa a la mano (18cm para agarrar exactamente la pieza que tocamos)
            Collider[] hits = Physics.OverlapSphere(hand.position, 0.18f);
            AssemblyPiece bestNear = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var p = hits[i].GetComponentInParent<AssemblyPiece>();
                if (p != null && (!ignoreSnapped || !p.IsSnapped))
                {
                    float d = Vector3.Distance(hand.position, p.transform.position);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestNear = p;
                    }
                }
            }
            if (bestNear != null) return bestNear;

            // 2. Si el puntero láser ya tiene una pieza en foco, priorizarla para precisión exacta
            if (pointer != null && pointer.HoveredPiece != null && (!ignoreSnapped || !pointer.HoveredPiece.IsSnapped))
            {
                return pointer.HoveredPiece;
            }

            // 3. SphereCastAll cónico usando el rayo Aim Pose del mando
            var tracker = hand.GetComponent<VRControllerTracker>();
            Ray ray = tracker != null ? tracker.GetAimRay() : new Ray(hand.position, hand.forward);
            RaycastHit[] rayHits = Physics.SphereCastAll(ray, 0.16f, maxInteractDistance);
            AssemblyPiece bestRayPiece = null;
            float bestRayDist = float.MaxValue;
            for (int i = 0; i < rayHits.Length; i++)
            {
                var p = rayHits[i].collider.GetComponentInParent<AssemblyPiece>();
                if (p != null && (!ignoreSnapped || !p.IsSnapped) && rayHits[i].distance < bestRayDist)
                {
                    bestRayDist = rayHits[i].distance;
                    bestRayPiece = p;
                }
            }
            if (bestRayPiece != null) return bestRayPiece;

            return null;
        }

        public void OnPointerPieceClick(AssemblyPiece piece, Transform hand)
        {
            if (piece == null || heldPiece != null) return;

            heldPiece = piece;
            activeGrabberTransform = hand != null ? hand : (rightHandAnchor != null ? rightHandAnchor : transform);
            heldPiece.Grab(activeGrabberTransform);
            TriggerHaptic(XRNode.RightHand, 0.85f, 0.15f);
        }

        public static void TriggerHaptic(XRNode node, float amplitude = 0.6f, float duration = 0.1f)
        {
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (device.isValid)
            {
                device.SendHapticImpulse(0, amplitude, duration);
            }
        }

        private void HandleInteraction()
        {
            if (playerCamera == null) return;

            // En VR (Meta Quest 3 / Meta XR Simulator), la interacción de agarre continuo se gestiona en UpdateVrControllers()
            // y los botones UI mediante VRRaycastPointer. Evitamos que los clics del ratón del simulador interfieran.
            if (IsVRPresent())
            {
                hoveredPiece = heldPiece == null
                    ? (rightPointer != null && rightPointer.HoveredPiece != null
                        ? rightPointer.HoveredPiece
                        : FindNearbyOrRaycastPiece(rightHandAnchor, rightPointer))
                    : null;
                return;
            }

            // Si el jugador tiene un arma funcional equipada, el ratón dispara el arma, no agarra piezas
            var activeWeapon = Object.FindAnyObjectByType<Shooting.WeaponShootingController>();
            if (activeWeapon != null && activeWeapon.IsHeld)
            {
                hoveredPiece = null;
                return;
            }

            bool ignoreSnapped = WeaponAssemblyManager.Instance != null &&
                                 WeaponAssemblyManager.Instance.currentMode == WorkbenchMode.Assembly;

            Ray ray = isCursorLocked
                ? playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f))
                : (Mouse.current != null ? playerCamera.ScreenPointToRay(Mouse.current.position.ReadValue()) : default);

            // Detectar si estamos apuntando a una pieza
            hoveredPiece = null;
            if (heldPiece == null && Physics.Raycast(ray, out RaycastHit hit, maxInteractDistance, interactableLayer))
            {
                var piece = hit.collider.GetComponentInParent<AssemblyPiece>();
                if (piece != null && (!ignoreSnapped || !piece.IsSnapped))
                {
                    hoveredPiece = piece;
                }
            }

            // Agarre continuo en Desktop manteniendo Clic Izquierdo o tecla E
            bool actionJustPressed = false;
            bool actionHeld = false;
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null)
            {
                if (Mouse.current.leftButton.wasPressedThisFrame) actionJustPressed = true;
                if (Mouse.current.leftButton.isPressed) actionHeld = true;
            }
            if (Keyboard.current != null)
            {
                if (Keyboard.current.eKey.wasPressedThisFrame) actionJustPressed = true;
                if (Keyboard.current.eKey.isPressed) actionHeld = true;
            }
#else
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.E)) actionJustPressed = true;
            if (Input.GetMouseButton(0) || Input.GetKey(KeyCode.E)) actionHeld = true;
#endif

            if (actionJustPressed && heldPiece == null)
            {
                // 1. Agarrar la pieza a la que apuntamos (se mantiene mientras se sostenga el clic/E)
                if (hoveredPiece != null)
                {
                    heldPiece = hoveredPiece;
                    activeGrabberTransform = playerCamera.transform;
                    dragPlane = new Plane(-playerCamera.transform.forward, heldPiece.transform.position);
                    heldPiece.Grab(activeGrabberTransform);
                }
                // 2. Si no hay pieza, interactuar con botones de interfaz en espacio 3D
                else if (Physics.Raycast(ray, out RaycastHit uiHit, maxInteractDistance, ~0))
                {
                    var btn = uiHit.collider.GetComponentInParent<UnityEngine.UI.Button>();
                    if (btn != null && btn.interactable)
                    {
                        btn.onClick.Invoke();
                    }
                }
            }
            else if (!actionHeld && heldPiece != null && activeGrabberTransform == playerCamera.transform)
            {
                // Soltar pieza automáticamente al soltar el clic o la tecla E
                heldPiece.Release();
                heldPiece = null;
                activeGrabberTransform = null;
            }
        }

        public void DropHeldPiece()
        {
            if (heldPiece != null)
            {
                heldPiece.Release();
                heldPiece = null;
            }
            activeGrabberTransform = null;
            hoveredPiece = null;
        }

        private void UpdateHeldPiecePosition()
        {
            if (heldPiece == null || heldPiece.gameObject == null || !heldPiece.gameObject.activeInHierarchy)
            {
                heldPiece = null;
                activeGrabberTransform = null;
                return;
            }

            // Si la pieza se acopló en este frame, liberarla automáticamente
            if (heldPiece.IsSnapped)
            {
                heldPiece = null;
                activeGrabberTransform = null;
                return;
            }

            // Si está agarrada por una mano VR directa, su posición ya se actualiza en AssemblyPiece relativo a holdParent
            if (activeGrabberTransform != null && (activeGrabberTransform == rightHandAnchor || activeGrabberTransform == leftHandAnchor))
            {
                return;
            }

            // Modo Desktop (PC con cámara)
            if (playerCamera == null) return;
            Vector3 targetHoldPos;
            if (isCursorLocked)
            {
                targetHoldPos = playerCamera.transform.position + playerCamera.transform.forward * holdDistance - playerCamera.transform.up * 0.12f;
            }
            else
            {
#if ENABLE_INPUT_SYSTEM
                Vector2 mousePos = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
                Vector2 mousePos = Input.mousePosition;
#endif
                Ray ray = playerCamera.ScreenPointToRay(mousePos);
                if (dragPlane.Raycast(ray, out float enter))
                {
                    targetHoldPos = ray.GetPoint(enter);
                }
                else
                {
                    targetHoldPos = playerCamera.transform.position + ray.direction * holdDistance;
                }
            }

            Quaternion targetHoldRot = playerCamera.transform.rotation * Quaternion.Euler(0f, 180f, 0f);
            heldPiece.SetTargetPositionDirect(targetHoldPos, targetHoldRot);
        }

        private void OnGUI()
        {
            if (!showDesktopHUD || XRSettings.isDeviceActive) return;

            var equippedGun = GetComponentInChildren<VRRangeAcademy.Shooting.WeaponShootingController>()
                           ?? (Camera.main != null ? Camera.main.GetComponentInChildren<VRRangeAcademy.Shooting.WeaponShootingController>() : null);

            if (equippedGun == null && isCursorLocked && (hoveredPiece != null || heldPiece != null))
            {
                float centerX = Screen.width * 0.5f;
                float centerY = Screen.height * 0.5f;
                float dotSize = 6f;

                GUI.color = new Color(0.2f, 1f, 0.8f, 0.85f);
                GUI.DrawTexture(new Rect(centerX - dotSize * 0.5f, centerY - dotSize * 0.5f, dotSize, dotSize), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }

            if (heldPiece != null)
            {
                GUI.skin.label.fontSize = 18;
                GUI.skin.label.fontStyle = FontStyle.Bold;
                GUI.color = new Color(0.2f, 1f, 0.8f);
                string holdHint = WeaponAssemblyManager.Instance != null && WeaponAssemblyManager.Instance.currentMode == WorkbenchMode.Disassembly
                    ? $"Desmontando: {heldPiece.displayName} -> Colócala en la alfombrilla de armero"
                    : $"Sosteniendo: {heldPiece.displayName} -> Llévala al holograma para encastrarla";
                GUI.Label(new Rect(Screen.width * 0.5f - 300f, Screen.height * 0.5f + 40f, 600f, 35f),
                    holdHint, new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter });
                GUI.color = Color.white;
            }
            else if (hoveredPiece != null)
            {
                GUI.skin.label.fontSize = 18;
                GUI.skin.label.fontStyle = FontStyle.Bold;
                GUI.color = new Color(1f, 0.9f, 0.3f);
                string hoverHint = hoveredPiece.IsSnapped
                    ? $"[Grip / Clic] Desarmar {hoveredPiece.displayName}"
                    : $"[Grip / Clic] Agarrar {hoveredPiece.displayName}";
                GUI.Label(new Rect(Screen.width * 0.5f - 300f, Screen.height * 0.5f + 40f, 600f, 35f),
                    hoverHint, new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter });
                GUI.color = Color.white;
            }

            GUI.skin.box.fontSize = 13;
            string modeName = WeaponAssemblyManager.Instance != null && WeaponAssemblyManager.Instance.currentMode == WorkbenchMode.Disassembly ? "DESARME" : "ARMAR";
            string controlsText = $"[MODO {modeName}] | [Quest 3: Grip / Trigger] Desarmar / Agarrar | [X] Modo Armar/Desarmar | [Y] Polígono | [Joystick Der] Giro";
            GUI.Box(new Rect(Screen.width * 0.5f - 620f, Screen.height - 40f, 1240f, 30f), controlsText);
        }
    }
}
