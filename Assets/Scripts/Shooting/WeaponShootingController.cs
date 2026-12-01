using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using CommonUsages = UnityEngine.XR.CommonUsages;
using VRRangeAcademy.Player;

namespace VRRangeAcademy.Shooting
{
    public enum WeaponFireMode
    {
        SemiAuto,
        FullAuto
    }

    /// <summary>
    /// Control integral de armas funcionales: Disparo balístico, apuntado libre 6DoF y ADS,
    /// recarga táctica, selector de fuego, simulación física al soltar/recoger y compatibilidad
    /// dual total (Meta Quest 3 OpenXR / Meta XR Simulator / Desktop PC).
    /// </summary>
    public class WeaponShootingController : MonoBehaviour
    {
        [Header("Datos Balísticos")]
        public string weaponId = "M1911";
        public string weaponName = "Pistola Colt M1911";
        public string caliber = ".45 ACP";
        public int magazineCapacity = 7;
        public int currentAmmo = 7;
        public float fireRate = 0.18f;
        public float damage = 50f;
        public float bulletRange = 120f;

        [Header("Modo de Disparo")]
        public WeaponFireMode fireMode = WeaponFireMode.SemiAuto;
        public bool canSwitchFireMode = false;
        [SerializeField] private float semiFireRate = 0.16f;
        [SerializeField] private float autoFireRate = 0.088f;

        [Header("Posicionamiento en Primera Persona (Desktop Fallback)")]
        [SerializeField] private Vector3 hipPosition = new Vector3(0.20f, -0.18f, 0.38f);
        [SerializeField] private Vector3 adsPosition = new Vector3(0.0f, -0.065f, 0.26f);
        [SerializeField] private float adsSpeed = 16f;

        [Header("Offset de Agarre en Mano VR (Meta Quest 3)")]
        [SerializeField] private Vector3 vrHandOffsetPos = new Vector3(0f, -0.045f, 0.08f);
        [SerializeField] private Vector3 vrHandOffsetRot = new Vector3(-8f, 0f, 0f);

        [Header("Zoom de Apuntado (ADS FOV)")]
        [SerializeField] private float adsFov = 46f;
        [SerializeField] private float defaultFov = 60f;
        [SerializeField] private float fovTransitionSpeed = 14f;

        [Header("Efectos Visuales (VFX)")]
        [SerializeField] private Transform muzzlePoint;
        [SerializeField] private Light muzzleLight;
        [SerializeField] private float muzzleForwardDist = 0.22f;

        [Header("Audio")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip[] gunshotClips;
        [SerializeField] private AudioClip reloadMagOutClip;
        [SerializeField] private AudioClip reloadMagInClip;
        [SerializeField] private AudioClip reloadChargeClip;
        [SerializeField] private AudioClip selectorSwitchClip;
        [SerializeField] private AudioClip dryFireClip;
        [SerializeField] private AudioClip equipClip;
        [SerializeField] private float gunshotPitch = 1.0f;

        [Header("Estado de Agarre y VR")]
        [SerializeField] private bool isHeldInHand = false;
        [SerializeField] private Transform primaryHolder;
        [SerializeField] private Transform secondaryHolder;
        [SerializeField] private bool isTwoHanded = false;

        private float lastFireTime = 0f;
        private bool isReloading = false;
        private bool isAiming = false;
        private Camera playerCamera;
        private LineRenderer tracerLine;

        // Recoil
        private Vector3 currentRecoilEuler;
        private Vector3 targetRecoilEuler;
        [SerializeField] private float recoilKickAngle = 2.4f;

        // Componentes físicos
        private Rigidbody weaponRb;
        private BoxCollider weaponCol;
        private float lastDropTime = 0f;

        // Mandos del jugador
        private Transform leftHandTransform;
        private Transform rightHandTransform;
        private VRControllerTracker rightTracker;
        private VRControllerTracker leftTracker;

        public bool IsHeld => isHeldInHand;
        public bool IsReloading => isReloading;
        public int CurrentAmmo => currentAmmo;
        public Transform PrimaryHolder => primaryHolder;

        private void Awake()
        {
            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.playOnAwake = false;
                audioSource.spatialBlend = 0.25f;
            }

            currentAmmo = magazineCapacity;
            SetupWeaponPhysics();
            SetupMuzzleAndTracer();
        }

        private void SetupWeaponPhysics()
        {
            weaponRb = GetComponent<Rigidbody>();
            if (weaponRb == null)
            {
                weaponRb = gameObject.AddComponent<Rigidbody>();
            }
            weaponRb.mass = 2.0f;
            weaponRb.linearDamping = 0.8f;
            weaponRb.angularDamping = 1.2f;
            weaponRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            weaponRb.isKinematic = true;
            weaponRb.useGravity = false;

            weaponCol = GetComponent<BoxCollider>();
            if (weaponCol == null)
            {
                weaponCol = gameObject.AddComponent<BoxCollider>();
            }
            weaponCol.size = new Vector3(0.08f, 0.20f, 0.35f);
            weaponCol.center = new Vector3(0f, 0.05f, 0.05f);
            weaponCol.enabled = false;
        }

        private void SetupMuzzleAndTracer()
        {
            if (muzzlePoint == null)
            {
                var mpGo = new GameObject("Muzzle_Point");
                mpGo.transform.SetParent(transform, false);
                mpGo.transform.localPosition = new Vector3(0f, 0.055f, muzzleForwardDist);
                muzzlePoint = mpGo.transform;
            }

            if (muzzleLight == null)
            {
                var lightGo = new GameObject("Muzzle_Light");
                lightGo.transform.SetParent(muzzlePoint, false);
                lightGo.transform.localPosition = Vector3.zero;
                muzzleLight = lightGo.AddComponent<Light>();
                muzzleLight.type = LightType.Point;
                muzzleLight.range = 5.5f;
                muzzleLight.color = new Color(1.0f, 0.85f, 0.4f);
                muzzleLight.intensity = 0f;
                muzzleLight.enabled = false;
            }

            var tracerGo = new GameObject("TracerRenderer");
            tracerGo.transform.SetParent(transform, false);
            tracerLine = tracerGo.AddComponent<LineRenderer>();
            tracerLine.useWorldSpace = true;
            tracerLine.startWidth = 0.024f;
            tracerLine.endWidth = 0.008f;
            tracerLine.positionCount = 2;
            tracerLine.enabled = false;

            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var traceMat = new Material(shader);
            traceMat.color = new Color(1f, 0.92f, 0.45f, 0.95f);
            if (traceMat.HasProperty("_BaseColor")) traceMat.SetColor("_BaseColor", new Color(1f, 0.92f, 0.45f, 0.95f));
            tracerLine.material = traceMat;
        }

        private void Start()
        {
            playerCamera = Camera.main;
            if (playerCamera != null)
            {
                defaultFov = playerCamera.fieldOfView;
            }

            FindPlayerHands();

            // Si hay rig VR o mandos presentes, equipar en la mano derecha de inmediato
            if (rightHandTransform != null && (IsVRPresent() || rightTracker != null))
            {
                EquipToHand(rightHandTransform);
            }
            else
            {
                // Modo Desktop (anclado a la cámara en primera persona)
                isHeldInHand = true;
                primaryHolder = playerCamera != null ? playerCamera.transform : transform.parent;
                if (playerCamera != null) transform.SetParent(playerCamera.transform, false);
                transform.localPosition = hipPosition;
                transform.localRotation = Quaternion.identity;
            }
        }

        private void FindPlayerHands()
        {
            var rig = GameObject.Find("XR_Assembly_PlayerRig") ?? GameObject.Find("XR_Origin_Rig");
            if (rig != null)
            {
                var right = rig.transform.Find("RightHand_OculusTouch") ?? rig.transform.Find("RightHand_Visual");
                var left = rig.transform.Find("LeftHand_OculusTouch") ?? rig.transform.Find("LeftHand_Visual");

                if (right != null)
                {
                    rightHandTransform = right;
                    rightTracker = right.GetComponent<VRControllerTracker>();
                }
                if (left != null)
                {
                    leftHandTransform = left;
                    leftTracker = left.GetComponent<VRControllerTracker>();
                }
            }
        }

        private void OnDisable()
        {
            if (playerCamera != null)
            {
                playerCamera.fieldOfView = defaultFov;
            }
        }

        public void SetupWeapon(string id, string name, string cal, int magCap, float dmg, float rate, bool allowFullAuto = false, WeaponFireMode initialMode = WeaponFireMode.SemiAuto)
        {
            weaponId = id;
            weaponName = name;
            caliber = cal;
            magazineCapacity = magCap;
            currentAmmo = magCap;
            damage = dmg;
            canSwitchFireMode = allowFullAuto;
            fireMode = initialMode;

            // Calibraciones específicas según arma
            if (id == "M1911")
            {
                adsPosition = new Vector3(0.000f, -0.052f, 0.28f);
                hipPosition = new Vector3(0.18f, -0.16f, 0.38f);
                vrHandOffsetPos = new Vector3(0.001f, -0.040f, 0.075f);
                vrHandOffsetRot = new Vector3(-8f, 0f, 0f);
                muzzleForwardDist = 0.20f;
                adsFov = 48f;
                recoilKickAngle = 2.6f;
            }
            else if (id == "M4A1")
            {
                adsPosition = new Vector3(0.000f, -0.088f, 0.28f);
                hipPosition = new Vector3(0.16f, -0.16f, 0.42f);
                vrHandOffsetPos = new Vector3(0.002f, -0.065f, 0.12f);
                vrHandOffsetRot = new Vector3(-6f, 0f, 0f);
                muzzleForwardDist = 0.55f;
                adsFov = 44f;
                recoilKickAngle = 1.8f;
            }
            else if (id == "AK74")
            {
                adsPosition = new Vector3(0.000f, -0.042f, 0.28f);
                hipPosition = new Vector3(0.16f, -0.16f, 0.42f);
                vrHandOffsetPos = new Vector3(-0.001f, -0.055f, 0.11f);
                vrHandOffsetRot = new Vector3(-6f, 0f, 0f);
                muzzleForwardDist = 0.58f;
                adsFov = 45f;
                recoilKickAngle = 2.1f;
            }
            else if (id == "UZI")
            {
                adsPosition = new Vector3(0.000f, -0.068f, 0.28f);
                hipPosition = new Vector3(0.16f, -0.16f, 0.38f);
                vrHandOffsetPos = new Vector3(0.001f, -0.050f, 0.09f);
                vrHandOffsetRot = new Vector3(-7f, 0f, 0f);
                muzzleForwardDist = 0.28f;
                adsFov = 48f;
                recoilKickAngle = 1.6f;
            }

            if (muzzlePoint != null)
            {
                muzzlePoint.localPosition = new Vector3(0f, 0.050f, muzzleForwardDist);
            }

            autoFireRate = rate;
            semiFireRate = allowFullAuto ? Mathf.Max(rate * 1.35f, 0.14f) : rate;

            LoadAudioClips(id);
        }

        private void LoadAudioClips(string id)
        {
            List<AudioClip> shots = new List<AudioClip>();

            if (id == "M1911")
            {
                gunshotPitch = 1.0f;
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/Handgun/Gunshots/sfx_wpn_hgn_gunshot_01.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/Handgun/Gunshots/sfx_wpn_hgn_gunshot_02.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/Handgun/Gunshots/sfx_wpn_hgn_gunshot_03.wav");

                reloadMagOutClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_02_magOut.wav");
                reloadMagInClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_04_magIn.wav");
                reloadChargeClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_05_charge.wav");
                selectorSwitchClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Foley/sfx_wpn_hgn_foley_aim_02.wav");
                dryFireClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Foley/sfx_wpn_hgn_foley_aim_01.wav");
                equipClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Foley/sfx_wpn_hgn_foley_equip_01.wav");
            }
            else if (id == "M4A1")
            {
                gunshotPitch = 1.02f;
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_01.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_02.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_03.wav");

                reloadMagOutClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_01_magOut.wav");
                reloadMagInClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_03_magIn.wav");
                reloadChargeClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_04_charge.wav");
                selectorSwitchClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_aim_02.wav");
                dryFireClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_aim_01.wav");
                equipClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav");
            }
            else if (id == "AK74")
            {
                gunshotPitch = 0.94f;
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_02.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_01.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_03.wav");

                reloadMagOutClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_01_magOut.wav");
                reloadMagInClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_03_magIn.wav");
                reloadChargeClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_04_charge.wav");
                selectorSwitchClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_aim_02.wav");
                dryFireClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_aim_01.wav");
                equipClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav");
            }
            else if (id == "UZI")
            {
                gunshotPitch = 1.15f;
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/AssaultRifle/Gunshots/sfx_wpn_ar_gunshot_03.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/Handgun/Gunshots/sfx_wpn_hgn_gunshot_02.wav");
                TryAddClip(shots, "Assets/FreeWeaponSFX_v1.1/Handgun/Gunshots/sfx_wpn_hgn_gunshot_01.wav");

                reloadMagOutClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_02_magOut.wav");
                reloadMagInClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_04_magIn.wav");
                reloadChargeClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_05_charge.wav");
                selectorSwitchClip = LoadClip("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_aim_02.wav");
                dryFireClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Foley/sfx_wpn_hgn_foley_aim_01.wav");
                equipClip = LoadClip("Assets/FreeWeaponSFX_v1.1/Handgun/Foley/sfx_wpn_hgn_foley_equip_01.wav");
            }

            if (shots.Count > 0)
            {
                gunshotClips = shots.ToArray();
            }
            else
            {
                gunshotClips = new AudioClip[] { CreateSyntheticGunshot(caliber) };
            }

            if (reloadMagOutClip == null) reloadMagOutClip = CreateSyntheticReloadOut();
            if (reloadChargeClip == null) reloadChargeClip = CreateSyntheticReloadCharge();
            if (dryFireClip == null) dryFireClip = CreateSyntheticDryFire();
            if (selectorSwitchClip == null) selectorSwitchClip = CreateSyntheticSelectorClick();
        }

        private static AudioClip LoadClip(string path)
        {
#if UNITY_EDITOR
            return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>(path);
#else
            return null;
#endif
        }

        private static void TryAddClip(List<AudioClip> list, string path)
        {
            var clip = LoadClip(path);
            if (clip != null) list.Add(clip);
        }

        private void Update()
        {
            if (rightHandTransform == null || leftHandTransform == null)
            {
                FindPlayerHands();
            }

            HandleInput();
            UpdateWeaponPosition();
            UpdateRecoil();
        }

        private void HandleInput()
        {
            // 0. Si el arma está en el suelo o mostrador (suelta), verificar si se recoge
            if (!isHeldInHand)
            {
                CheckPickupWeapon();
                return;
            }

            // 1. Selector de modo de fuego (FullAuto / SemiAuto)
            bool toggleModePressed = false;
            if (Keyboard.current != null && (Keyboard.current.bKey.wasPressedThisFrame || Keyboard.current.vKey.wasPressedThisFrame))
            {
                toggleModePressed = true;
            }
            if (Gamepad.current != null && Gamepad.current.buttonWest.wasPressedThisFrame)
            {
                toggleModePressed = true;
            }

            if (toggleModePressed && canSwitchFireMode)
            {
                ToggleFireMode();
            }

            // 2. Detección de Disparo (Trigger VR + Clic Izquierdo Ratón + Espacio)
            bool isFiring = CheckFireInput();

            // 3. Detección de Apuntado (ADS / 2 Manos)
            isAiming = CheckAimInput();
            CheckTwoHandGrip();

            // 4. Recarga de Munición (Tecla [R], Botón [A] o [X] en VR, o Gesto Táctico)
            bool reloadPressed = CheckReloadInput();
            if (reloadPressed && !isReloading)
            {
                StartCoroutine(ReloadSequence());
            }

            // 5. Soltar el Arma (Tecla [G], Botón [B] en mano derecha en VR)
            bool dropPressed = CheckDropInput();
            if (dropPressed && isHeldInHand && Time.time - lastDropTime > 0.4f)
            {
                DropWeapon();
                return;
            }

            // 6. Ejecución del Disparo
            float currentRate = fireMode == WeaponFireMode.FullAuto ? autoFireRate : semiFireRate;
            if (isFiring && Time.time >= lastFireTime + currentRate && !isReloading)
            {
                TryShoot();
            }
        }

        private bool CheckFireInput()
        {
            if (fireMode == WeaponFireMode.FullAuto)
            {
                if (Mouse.current != null && Mouse.current.leftButton.isPressed) return true;
                if (Keyboard.current != null && Keyboard.current.spaceKey.isPressed) return true;
                if (Gamepad.current != null && Gamepad.current.rightTrigger.ReadValue() > 0.25f) return true;
                if (rightTracker != null && rightTracker.IsTriggerPressed(0.25f)) return true;
                if (IsDirectOpenXRTriggerHeld()) return true;
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.XR.XRController.rightHand != null)
                {
                    var trig = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
                    if (trig != null && trig.ReadValue() > 0.25f) return true;
                    var trigBtn = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("triggerPressed");
                    if (trigBtn != null && trigBtn.isPressed) return true;
                }
#endif
            }
            else
            {
                if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) return true;
                if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) return true;
                if (Gamepad.current != null && Gamepad.current.rightTrigger.wasPressedThisFrame) return true;
                if (rightTracker != null && rightTracker.WasTriggerPressedThisFrame(0.25f)) return true;
                if (IsDirectOpenXRTriggerJustPressed()) return true;
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.XR.XRController.rightHand != null)
                {
                    var trigBtn = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("triggerPressed");
                    if (trigBtn != null && trigBtn.wasPressedThisFrame) return true;
                    var trig = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("trigger");
                    if (trig != null && trig.ReadValue() > 0.25f && !wasDirectOpenXRTriggerHeld) return true;
                }
#endif
            }
            return false;
        }

        private bool CheckAimInput()
        {
            if (Mouse.current != null && Mouse.current.rightButton.isPressed) return true;
            if (Gamepad.current != null && Gamepad.current.leftTrigger.ReadValue() > 0.25f) return true;
            if (leftTracker != null && leftTracker.IsTriggerPressed(0.25f)) return true;
            return false;
        }

        private bool CheckReloadInput()
        {
            if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame) return true;
            if (Gamepad.current != null && (Gamepad.current.buttonNorth.wasPressedThisFrame || Gamepad.current.buttonWest.wasPressedThisFrame)) return true;
            if (rightTracker != null && (rightTracker.WasPrimaryButtonPressedThisFrame() || rightTracker.IsPrimaryButtonPressed())) return true;
            if (leftTracker != null && (leftTracker.WasPrimaryButtonPressedThisFrame() || leftTracker.IsPrimaryButtonPressed())) return true;

            // Detección directa por InputDevices (Botón A en mano derecha o X en mano izquierda)
            var rDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
            if (rDev.isValid && rDev.TryGetFeatureValue(CommonUsages.primaryButton, out bool aBtn) && aBtn) return true;

            var lDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.LeftHand);
            if (lDev.isValid && lDev.TryGetFeatureValue(CommonUsages.primaryButton, out bool xBtn) && xBtn) return true;

#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.XR.XRController.rightHand != null)
            {
                var btnA = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton");
                if (btnA != null && btnA.wasPressedThisFrame) return true;
            }
            if (UnityEngine.InputSystem.XR.XRController.leftHand != null)
            {
                var btnX = UnityEngine.InputSystem.XR.XRController.leftHand.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton");
                if (btnX != null && btnX.wasPressedThisFrame) return true;
            }
#endif

            // Recarga táctica por proximidad de la mano izquierda
            if (leftHandTransform != null && !isTwoHanded && !isReloading)
            {
                float distLeft = Vector3.Distance(leftHandTransform.position, transform.position);
                if (distLeft < 0.35f && ((leftTracker != null && leftTracker.IsGripPressed(0.25f)) || (lDev.isValid && lDev.TryGetFeatureValue(CommonUsages.grip, out float lG) && lG > 0.25f)))
                {
                    return true;
                }
            }
            return false;
        }

        private bool CheckDropInput()
        {
            if (Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame) return true;
            if (Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame) return true;

            // Botón 'B' en mano derecha para soltar el arma de manera directa y limpia
            if (rightTracker != null && (rightTracker.WasSecondaryButtonPressedThisFrame() || rightTracker.IsSecondaryButtonPressed())) return true;

            var rDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
            if (rDev.isValid && rDev.TryGetFeatureValue(CommonUsages.secondaryButton, out bool bBtn) && bBtn) return true;

#if ENABLE_INPUT_SYSTEM
            if (UnityEngine.InputSystem.XR.XRController.rightHand != null)
            {
                var btnB = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("secondaryButton");
                if (btnB != null && btnB.wasPressedThisFrame) return true;
            }
#endif

            return false;
        }

        private bool wasDirectOpenXRTriggerHeld = false;
        private bool IsDirectOpenXRTriggerHeld()
        {
            var dev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
            if (dev.isValid)
            {
                if (dev.TryGetFeatureValue(CommonUsages.trigger, out float t) && t > 0.25f) return true;
                if (dev.TryGetFeatureValue(CommonUsages.triggerButton, out bool tb) && tb) return true;
            }
            return false;
        }

        private bool IsDirectOpenXRTriggerJustPressed()
        {
            bool isDown = IsDirectOpenXRTriggerHeld();
            bool just = isDown && !wasDirectOpenXRTriggerHeld;
            wasDirectOpenXRTriggerHeld = isDown;
            return just;
        }

        public void ToggleFireMode()
        {
            if (!canSwitchFireMode) return;

            fireMode = fireMode == WeaponFireMode.SemiAuto ? WeaponFireMode.FullAuto : WeaponFireMode.SemiAuto;
            PlaySound(selectorSwitchClip, 1.15f);

            string modeName = fireMode == WeaponFireMode.FullAuto ? "AUTOMÁTICO" : "SEMIAUTOMÁTICO";
            Debug.Log($"<color=#00FFCC>[Selector de Tiro] {weaponName}: {modeName}</color>");
        }

        public void EquipToHand(Transform hand)
        {
            if (hand == null) return;

            isHeldInHand = true;
            primaryHolder = hand;
            transform.SetParent(hand, false);
            transform.localPosition = vrHandOffsetPos;
            transform.localRotation = Quaternion.Euler(vrHandOffsetRot);

            if (weaponRb != null)
            {
                weaponRb.isKinematic = true;
                weaponRb.useGravity = false;
            }
            if (weaponCol != null)
            {
                weaponCol.enabled = false;
            }

            PlaySound(equipClip, 1.0f);
            TriggerRightHaptic(0.6f, 0.12f);
            Debug.Log($"<color=#00FFAA>[WeaponShootingController] Arma equipada en mano: {hand.name}</color>");
        }

        public void DropWeapon()
        {
            if (!isHeldInHand) return;

            isHeldInHand = false;
            isTwoHanded = false;
            primaryHolder = null;
            secondaryHolder = null;
            lastDropTime = Time.time;

            transform.SetParent(null, true);

            if (weaponRb == null) weaponRb = gameObject.AddComponent<Rigidbody>();
            weaponRb.isKinematic = false;
            weaponRb.useGravity = true;
            weaponRb.linearVelocity = Vector3.down * 0.4f;
            weaponRb.angularVelocity = Random.insideUnitSphere * 0.4f;

            if (weaponCol == null)
            {
                weaponCol = gameObject.AddComponent<BoxCollider>();
                weaponCol.size = new Vector3(0.08f, 0.20f, 0.35f);
                weaponCol.center = new Vector3(0f, 0.05f, 0.05f);
            }
            weaponCol.enabled = true;

            PlaySound(reloadMagOutClip, 0.85f);
            TriggerRightHaptic(0.45f, 0.10f);
            Debug.Log($"<color=#FFCC00>[WeaponShootingController] Arma soltada al entorno físico: {weaponName}</color>");
        }

        private void CheckPickupWeapon()
        {
            // 1. Proximidad mano derecha en VR (Grip o Trigger)
            if (rightHandTransform != null)
            {
                float distRight = Vector3.Distance(rightHandTransform.position, transform.position);
                bool rGrip = (rightTracker != null && (rightTracker.IsGripPressed(0.25f) || rightTracker.IsTriggerPressed(0.25f)));
                var rDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
                if (rDev.isValid)
                {
                    if (rDev.TryGetFeatureValue(CommonUsages.grip, out float g) && g > 0.25f) rGrip = true;
                    if (rDev.TryGetFeatureValue(CommonUsages.trigger, out float t) && t > 0.25f) rGrip = true;
                }
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.XR.XRController.rightHand != null)
                {
                    var gControl = UnityEngine.InputSystem.XR.XRController.rightHand.GetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("grip");
                    if (gControl != null && gControl.ReadValue() > 0.25f) rGrip = true;
                }
#endif
                if (distRight < 0.65f && rGrip)
                {
                    EquipToHand(rightHandTransform);
                    return;
                }
            }

            // 2. Proximidad mano izquierda en VR
            if (leftHandTransform != null)
            {
                float distLeft = Vector3.Distance(leftHandTransform.position, transform.position);
                bool lGrip = (leftTracker != null && (leftTracker.IsGripPressed(0.25f) || leftTracker.IsTriggerPressed(0.25f)));
                var lDev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.LeftHand);
                if (lDev.isValid)
                {
                    if (lDev.TryGetFeatureValue(CommonUsages.grip, out float g) && g > 0.25f) lGrip = true;
                    if (lDev.TryGetFeatureValue(CommonUsages.trigger, out float t) && t > 0.25f) lGrip = true;
                }
#if ENABLE_INPUT_SYSTEM
                if (UnityEngine.InputSystem.XR.XRController.leftHand != null)
                {
                    var gControl = UnityEngine.InputSystem.XR.XRController.leftHand.GetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("grip");
                    if (gControl != null && gControl.ReadValue() > 0.25f) lGrip = true;
                }
#endif
                if (distLeft < 0.65f && lGrip)
                {
                    EquipToHand(leftHandTransform);
                    return;
                }
            }

            // 3. Fallback PC / Simulator con tecla [E] o [G] o Clic
            if (Keyboard.current != null && (Keyboard.current.eKey.wasPressedThisFrame || Keyboard.current.gKey.wasPressedThisFrame || Keyboard.current.fKey.wasPressedThisFrame))
            {
                var cam = Camera.main;
                if (cam != null && Vector3.Distance(cam.transform.position, transform.position) < 3.5f)
                {
                    EquipToHand(rightHandTransform != null ? rightHandTransform : cam.transform);
                    return;
                }
            }
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                var cam = Camera.main;
                if (cam != null)
                {
                    Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
                    if (Physics.Raycast(ray, out RaycastHit hit, 3.5f) && (hit.transform == transform || hit.transform.IsChildOf(transform)))
                    {
                        EquipToHand(rightHandTransform != null ? rightHandTransform : cam.transform);
                        return;
                    }
                }
            }
        }

        private void CheckTwoHandGrip()
        {
            if (leftHandTransform == null || primaryHolder == null)
            {
                isTwoHanded = false;
                return;
            }

            Vector3 foregripPos = transform.position + transform.forward * 0.20f;
            float distToForegrip = Vector3.Distance(leftHandTransform.position, foregripPos);
            bool leftGrip = leftTracker != null && leftTracker.IsGripPressed(0.35f);

            if (leftGrip && distToForegrip < 0.30f)
            {
                if (!isTwoHanded)
                {
                    isTwoHanded = true;
                    secondaryHolder = leftHandTransform;
                    TriggerLeftHaptic(0.5f, 0.1f);
                }
            }
            else if (!leftGrip || distToForegrip > 0.45f)
            {
                isTwoHanded = false;
                secondaryHolder = null;
            }
        }

        private void TryShoot()
        {
            lastFireTime = Time.time;

            if (currentAmmo <= 0)
            {
                PlaySound(dryFireClip, 1.2f);
                return;
            }

            currentAmmo--;
            ExecuteShot();
        }

        private void ExecuteShot()
        {
            // 1. Sonido de disparo
            if (gunshotClips != null && gunshotClips.Length > 0)
            {
                int idx = Random.Range(0, gunshotClips.Length);
                PlaySound(gunshotClips[idx], gunshotPitch * Random.Range(0.97f, 1.03f));
            }

            // 2. Destello de boca de cañón (Muzzle Flash)
            StartCoroutine(FlashMuzzleLight());

            // 3. Retroceso balístico
            float recoilFactor = isTwoHanded ? 0.45f : 1.0f;
            targetRecoilEuler += new Vector3(-recoilKickAngle * recoilFactor, Random.Range(-0.35f, 0.35f) * recoilFactor, 0f);
            TriggerRightHaptic(0.85f * recoilFactor, 0.12f);
            if (isTwoHanded)
            {
                TriggerLeftHaptic(0.55f, 0.10f);
            }

            // 4. Registrar disparo en polígono
            if (ShootingRangeManager.Instance != null)
            {
                ShootingRangeManager.Instance.RegisterShot();
            }

            // 5. Raycast balístico
            Vector3 shootOrigin = muzzlePoint != null ? muzzlePoint.position : transform.position + transform.forward * muzzleForwardDist;
            Vector3 shootDir = transform.forward;

            if (!isAiming && !isTwoHanded)
            {
                Vector3 spread = Random.insideUnitSphere * 0.015f;
                shootDir = (shootDir + spread).normalized;
            }

            Ray ray = new Ray(shootOrigin, shootDir);
            Vector3 hitPoint = ray.origin + ray.direction * bulletRange;
            Vector3 hitNormal = -ray.direction;

            if (Physics.Raycast(ray, out RaycastHit hit, bulletRange))
            {
                hitPoint = hit.point;
                hitNormal = hit.normal;

                var target = hit.collider.GetComponentInParent<TargetHitReceiver>();
                if (target != null)
                {
                    target.TakeHit(hitPoint, hitNormal, damage);
                    Debug.Log($"<color=#00FFAA>[WeaponShootingController] ¡IMPACTO EN BLANCO! {hit.collider.name} Daño: {damage}</color>");
                }
            }

            // 6. Trazadora visual de bala
            StartCoroutine(RenderTracer(shootOrigin, hitPoint));

            Debug.Log($"[WeaponShootingController] Disparo: {weaponName} | Munición: {currentAmmo}/{magazineCapacity}");
        }

        private IEnumerator FlashMuzzleLight()
        {
            if (muzzleLight != null)
            {
                muzzleLight.enabled = true;
                muzzleLight.intensity = Random.Range(5.0f, 6.5f);
                yield return new WaitForSeconds(0.04f);
                muzzleLight.enabled = false;
            }
        }

        private IEnumerator RenderTracer(Vector3 start, Vector3 end)
        {
            if (tracerLine != null)
            {
                tracerLine.enabled = true;
                tracerLine.SetPosition(0, start);
                tracerLine.SetPosition(1, end);
                yield return new WaitForSeconds(0.08f);
                tracerLine.enabled = false;
            }
        }

        private IEnumerator ReloadSequence()
        {
            isReloading = true;
            Debug.Log($"<color=#00EEFF>[WeaponShootingController] Iniciando secuencia de recarga para {weaponName}...</color>");

            // Fase 1: Extraer cargador vacío
            if (reloadMagOutClip != null) PlaySound(reloadMagOutClip, 1.0f);
            TriggerRightHaptic(0.4f, 0.08f);
            yield return new WaitForSeconds(0.35f);

            // Fase 2: Insertar cargador nuevo
            if (reloadMagInClip != null) PlaySound(reloadMagInClip, 1.0f);
            else if (reloadChargeClip != null) PlaySound(reloadChargeClip, 0.95f);
            TriggerLeftHaptic(0.6f, 0.12f);
            yield return new WaitForSeconds(0.40f);

            // Fase 3: Accionar corredera / cerrojo
            if (reloadChargeClip != null) PlaySound(reloadChargeClip, 1.05f);
            TriggerRightHaptic(0.7f, 0.14f);
            yield return new WaitForSeconds(0.30f);

            currentAmmo = magazineCapacity;
            isReloading = false;
            Debug.Log($"<color=#00FF99>[WeaponShootingController] {weaponName} RECARGADA: {currentAmmo}/{magazineCapacity}</color>");
        }

        private void UpdateWeaponPosition()
        {
            if (!isHeldInHand) return;

            // Caso A: Empuñada en mano VR (6DoF)
            if (primaryHolder != null && primaryHolder != (playerCamera != null ? playerCamera.transform : null))
            {
                if (isTwoHanded && secondaryHolder != null)
                {
                    // Agarre a dos manos: orientar el cañón suavemente hacia la mano delantera
                    Vector3 lookDir = (secondaryHolder.position - primaryHolder.position).normalized;
                    if (lookDir.sqrMagnitude > 0.001f)
                    {
                        Quaternion targetRot = Quaternion.LookRotation(lookDir, primaryHolder.up);
                        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 24f);
                    }
                }
                else if (rightTracker != null && rightTracker.TryGetAimPose(out _, out Vector3 aimDir))
                {
                    // Alinear el cañón exactamente con la dirección de puntería natural del mando
                    Quaternion targetRot = Quaternion.LookRotation(aimDir, primaryHolder.up) * Quaternion.Euler(vrHandOffsetRot);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 28f);
                }
                else
                {
                    // Rotación local compensada en reposo
                    transform.localRotation = Quaternion.Slerp(transform.localRotation, Quaternion.Euler(vrHandOffsetRot), Time.deltaTime * 20f);
                }

                // Posición anclada a la mano
                transform.localPosition = Vector3.Lerp(transform.localPosition, vrHandOffsetPos, Time.deltaTime * 20f);
                return;
            }

            // Caso B: Desktop (anclada a la cámara en primera persona)
            Vector3 targetPos = isAiming ? adsPosition : hipPosition;
            transform.localPosition = Vector3.Lerp(transform.localPosition, targetPos, Time.deltaTime * adsSpeed);

            if (playerCamera != null)
            {
                float targetFov = isAiming ? adsFov : defaultFov;
                playerCamera.fieldOfView = Mathf.Lerp(playerCamera.fieldOfView, targetFov, Time.deltaTime * fovTransitionSpeed);
            }
        }

        private void UpdateRecoil()
        {
            targetRecoilEuler = Vector3.Lerp(targetRecoilEuler, Vector3.zero, Time.deltaTime * 14f);
            currentRecoilEuler = Vector3.Lerp(currentRecoilEuler, targetRecoilEuler, Time.deltaTime * 24f);

            if (!isHeldInHand) return;

            // Aplicar retroceso como multiplicador aditivo sobre la orientación actual
            transform.localRotation *= Quaternion.Euler(currentRecoilEuler);
        }

        private void TriggerRightHaptic(float amplitude, float duration)
        {
            if (rightTracker != null)
            {
                rightTracker.SendHaptic(amplitude, duration);
                return;
            }
            var dev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
            if (dev.isValid) dev.SendHapticImpulse(0, amplitude, duration);
        }

        private void TriggerLeftHaptic(float amplitude, float duration)
        {
            if (leftTracker != null)
            {
                leftTracker.SendHaptic(amplitude, duration);
                return;
            }
            var dev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.LeftHand);
            if (dev.isValid) dev.SendHapticImpulse(0, amplitude, duration);
        }

        private void PlaySound(AudioClip clip, float pitch = 1f)
        {
            if (clip != null && audioSource != null)
            {
                audioSource.pitch = pitch;
                audioSource.PlayOneShot(clip);
            }
        }

        private void OnGUI()
        {
            if (Camera.main == null) return;

            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight
            };

            float panelW = 440f;
            float panelH = 76f;
            float x = Screen.width - panelW - 30f;
            float y = Screen.height - panelH - 30f;

            GUI.color = new Color(0.04f, 0.12f, 0.18f, 0.90f);
            GUI.DrawTexture(new Rect(x, y, panelW, panelH), Texture2D.whiteTexture);

            GUI.color = new Color(0f, 0.85f, 1f, 0.80f);
            GUI.DrawTexture(new Rect(x, y, panelW, 2f), Texture2D.whiteTexture);

            GUI.color = isReloading ? new Color(1f, 0.8f, 0.2f) : (currentAmmo == 0 ? new Color(1f, 0.25f, 0.25f) : Color.white);
            string ammoText = isReloading ? "RECARGANDO..." : $"{currentAmmo} / {magazineCapacity}";
            if (!isHeldInHand) ammoText += "  [EN SUELO/MESA]";
            else if (isTwoHanded) ammoText += "  [2 MANOS]";
            GUI.Label(new Rect(x + 10f, y + 8f, panelW - 20f, 26f), ammoText, style);

            string modeStr = fireMode == WeaponFireMode.FullAuto ? "[AUTO]" : "[SEMI]";
            string switchHint = canSwitchFireMode ? " | [B] Modo" : "";
            string reloadHint = " | [R / A / X] Recargar";
            string dropHint = isHeldInHand ? " | [B / G] Soltar" : " | [Grip / E] Recoger";

            style.fontSize = 11;
            style.fontStyle = FontStyle.Normal;
            GUI.color = new Color(0.2f, 0.9f, 1.0f);
            GUI.Label(new Rect(x + 10f, y + 40f, panelW - 20f, 24f), $"{weaponName.ToUpper()}  {modeStr}{switchHint}{reloadHint}{dropHint}", style);
            GUI.color = Color.white;
        }

        public static bool IsVRPresent()
        {
            return VRRangeAcademy.Assembly.AssemblyPlayerController.IsVRPresent();
        }

        #region Synthetic Audio Fallbacks
        private static AudioClip CreateSyntheticGunshot(string cal)
        {
            int sampleRate = 44100;
            float duration = 0.45f;
            int length = (int)(sampleRate * duration);
            float[] data = new float[length];
            float baseFreq = cal.Contains(".45") ? 95f : (cal.Contains("5.56") ? 140f : (cal.Contains("5.45") ? 130f : 160f));

            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float initialCrack = Mathf.Exp(-t * 110f) * (Random.value * 2f - 1f) * 1.0f;
                float boom = Mathf.Sin(2f * Mathf.PI * baseFreq * Mathf.Exp(-t * 22f) * t) * Mathf.Exp(-t * 12f) * 0.8f;
                float tail = (Random.value * 2f - 1f) * Mathf.Exp(-t * 8f) * 0.35f;
                data[i] = Mathf.Clamp(initialCrack + boom + tail, -1f, 1f) * 0.95f;
            }

            var clip = AudioClip.Create("Gunshot_" + cal.Replace(" ", "_"), length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSyntheticReloadOut()
        {
            int sampleRate = 44100;
            int length = (int)(sampleRate * 0.35f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                data[i] = Mathf.Exp(-t * 30f) * Mathf.Sin(2f * Mathf.PI * 800f * t) * 0.6f;
            }
            var clip = AudioClip.Create("ReloadMagOut", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSyntheticReloadCharge()
        {
            int sampleRate = 44100;
            int length = (int)(sampleRate * 0.35f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                data[i] = Mathf.Exp(-t * 35f) * Mathf.Sin(2f * Mathf.PI * 1400f * t) * 0.7f;
            }
            var clip = AudioClip.Create("ReloadCharge", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSyntheticDryFire()
        {
            int sampleRate = 44100;
            int length = (int)(sampleRate * 0.08f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                data[i] = Mathf.Sin(2f * Mathf.PI * 2200f * t) * Mathf.Exp(-t * 90f) * 0.6f;
            }
            var clip = AudioClip.Create("DryFireClick", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSyntheticSelectorClick()
        {
            int sampleRate = 44100;
            int length = (int)(sampleRate * 0.04f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                data[i] = Mathf.Sin(2f * Mathf.PI * 3200f * t) * Mathf.Exp(-t * 120f) * 0.5f;
            }
            var clip = AudioClip.Create("SelectorClick", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
        #endregion
    }
}
