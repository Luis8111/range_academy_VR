using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using TMPro;

namespace VRRangeAcademy.Assembly
{
    [Serializable]
    public class WeaponPartData
    {
        public string partId;
        public string displayName;
        public string meshName;
        public string functionDescription;
        public Vector3 tableLocalPos;
        public Vector3 tableLocalRot;
        public Vector3 socketLocalPos;
        public Vector3 socketLocalRot;
        public Vector3 scale = Vector3.one;
    }

    [Serializable]
    public class WeaponData
    {
        public string weaponId;
        public string weaponName;
        public string caliber;
        public string fbxPath;
        public float modelScale = 1.8f;
        public Vector3 hologramOffset = new Vector3(0f, 1.48f, 1.42f);
        public Vector3 hologramEuler = new Vector3(0f, 85f, -8f);
        public List<WeaponPartData> parts = new List<WeaponPartData>();
    }

    public enum WorkbenchMode
    {
        Disassembly, // Desarme de campaña interactivo con Oculus Quest 3
        Assembly     // Ensamble técnico hacia el holograma
    }

    public class WeaponAssemblyManager : MonoBehaviour
    {
        public static WeaponAssemblyManager Instance { get; private set; }

        [Header("Modo de Banco (Desarme / Ensamble)")]
        public WorkbenchMode currentMode = WorkbenchMode.Assembly;
        public bool IsDirectRangeMode { get; private set; } = false;

        [Header("Definición de Armas")]
        [SerializeField] private List<WeaponData> availableWeapons = new List<WeaponData>();
        [SerializeField] private int currentWeaponIndex = 0;

        [Header("Contenedores de Escena")]
        [SerializeField] private Transform piecesContainer;
        [SerializeField] private Transform hologramContainer;
        [SerializeField] private GuidanceArrow guidanceArrow;

        [Header("Materiales")]
        [SerializeField] private Material gunMaterial;
        [SerializeField] private Material hologramMaterial;
        [SerializeField] private Material socketGlowMaterial;

        [Header("UI Holográfica / HUD")]
        [SerializeField] private TextMeshProUGUI txtWeaponTitle;
        [SerializeField] private TextMeshProUGUI txtStepCounter;
        [SerializeField] private TextMeshProUGUI txtStepTitle;
        [SerializeField] private TextMeshProUGUI txtStepDescription;
        [SerializeField] private TextMeshProUGUI txtControlsHint;
        [SerializeField] private Button btnPrevWeapon;
        [SerializeField] private Button btnNextWeapon;
        [SerializeField] private Button btnDirectToRange;
        [SerializeField] private Button btnReturnToMainMenu;
        [SerializeField] private GameObject panelCompletion;
        [SerializeField] private TextMeshProUGUI txtCompletionTitle;
        [SerializeField] private Button btnProceedToShootingRange;
        [SerializeField] private Button btnResetAssembly;

        [Header("Audio")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip snapClip;
        [SerializeField] private AudioClip slideRackClip;
        [SerializeField] private AudioClip completionChimeClip;

        [Header("Escena Siguiente")]
        [SerializeField] private string shootingRangeSceneName = "ShootingRange";

        private List<AssemblyPiece> activePieces = new List<AssemblyPiece>();
        private int currentStepIndex = 0;
        private int totalSnappedCount = 0;
        private int totalDisassembledCount = 0;
        private bool isAssemblyCompleted = false;
        private bool isDisassemblyCompleted = false;

        public bool IsCompleted => currentMode == WorkbenchMode.Disassembly ? isDisassemblyCompleted : isAssemblyCompleted;
        public int CurrentWeaponIndex => currentWeaponIndex;

        private void Awake()
        {
            Instance = this;

            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
            }

            if (snapClip == null) snapClip = CreateMechanicalSnapClip();
            if (slideRackClip == null) slideRackClip = CreateSlideRackClip();
            if (completionChimeClip == null) completionChimeClip = CreateCompletionChimeClip();

            InitializeDefaultWeaponsIfEmpty();
        }

        private void Start()
        {
            HookUI();

            if (PlayerPrefs.GetInt("DirectToRange", 0) == 1)
            {
                PlayerPrefs.SetInt("DirectToRange", 0);
                PlayerPrefs.Save();
                IsDirectRangeMode = true;
            }

            if (IsDirectRangeMode)
            {
                EnterDirectRangeMode();
            }
            else
            {
                LoadWeapon(currentWeaponIndex);
            }
        }

        public void EnterDirectRangeMode()
        {
            currentMode = WorkbenchMode.Assembly;
            isAssemblyCompleted = true;
            isDisassemblyCompleted = true;

            if (panelCompletion != null) panelCompletion.SetActive(false);

            // 1. Limpiar cualquier ensamble previo
            ClearActiveAssembly();

            // 2. Colocar el arma armada en la mesa de trabajo (sin flecha de desarme)
            if (availableWeapons != null && currentWeaponIndex < availableWeapons.Count)
            {
                var curW = availableWeapons[currentWeaponIndex];
                BuildWeaponHologram(curW);
                if (hologramContainer != null)
                {
                    var ghost = hologramContainer.Find("Ghost_" + curW.weaponId);
                    if (ghost != null) ghost.gameObject.SetActive(false);
                }

                BuildWeaponPiecesOnTable(curW);
                for (int i = 0; i < activePieces.Count; i++)
                {
                    if (activePieces[i] != null)
                    {
                        activePieces[i].SnapToSocketImmediate();
                    }
                }

                if (guidanceArrow != null) guidanceArrow.SetVisible(false);

                // Configurar textos del HUD
                if (txtWeaponTitle != null) txtWeaponTitle.text = $"[POLÍGONO DE TIRO LIBRE] {curW.weaponName.ToUpper()}";
                if (txtStepCounter != null) txtStepCounter.text = "<color=#00FFAA>[LÍNEA DE TIRO HABILITADA]</color> Tiro Libre Directo";
                if (txtStepTitle != null) txtStepTitle.text = $"Arma Activa: {curW.weaponName} ({curW.caliber})";
                if (txtStepDescription != null) txtStepDescription.text = "Dispara a las dianas reactivas (5m, 11m, 18m). Usa [B] para selector de tiro. Teclas 1-4 o [X] para cambiar arma.";
                if (txtControlsHint != null) txtControlsHint.text = "<b>Disparo:</b> Gatillo / Clic Izq | <b>Mira:</b> Clic Der | <b>Selector:</b> [B] | <b>Cambio de Arma:</b> [1-4] / [X] | <b>Menú:</b> [M]";

                // 3. Equipar arma funcional inmediatamente al jugador
                EquipFunctionalWeaponToPlayer(curW);

                // 4. Desbloquear polígono de tiro y compuerta inmediatamente
                if (Shooting.ShootingRangeManager.Instance != null)
                {
                    Shooting.ShootingRangeManager.Instance.UnlockRange(curW.weaponName, true);
                }

                // 5. Teleportar al jugador inmediatamente al Puesto B detrás de la línea roja de tiro (X=4.6, Z=4.2)
                var player = FindAnyObjectByType<AssemblyPlayerController>();
                if (player != null)
                {
                    player.TeleportTo(new Vector3(4.6f, 0f, 4.2f), 0f, 0f);
                }
            }
        }

        private void Update()
        {
            HandleKeyboardWeaponSwitch();
        }

        public void ToggleWorkbenchMode()
        {
            currentMode = currentMode == WorkbenchMode.Disassembly ? WorkbenchMode.Assembly : WorkbenchMode.Disassembly;
            PlaySound(snapClip, 1.2f);
            LoadWeapon(currentWeaponIndex);
        }

        public void SetWorkbenchMode(WorkbenchMode mode)
        {
            if (currentMode == mode) return;
            currentMode = mode;
            PlaySound(snapClip, 1.2f);
            LoadWeapon(currentWeaponIndex);
        }

        private void HandleKeyboardWeaponSwitch()
        {
            if (Keyboard.current == null) return;

            if (Keyboard.current.xKey.wasPressedThisFrame)
            {
                var player = FindAnyObjectByType<AssemblyPlayerController>();
                if (player != null && player.transform.position.x > 1.6f)
                {
                    OnNextWeaponClicked();
                }
                else
                {
                    ToggleWorkbenchMode();
                }
            }

            if (Keyboard.current.digit1Key.wasPressedThisFrame) SwitchWeapon(0);
            if (Keyboard.current.digit2Key.wasPressedThisFrame) SwitchWeapon(1);
            if (Keyboard.current.digit3Key.wasPressedThisFrame) SwitchWeapon(2);
            if (Keyboard.current.digit4Key.wasPressedThisFrame) SwitchWeapon(3);

            if (Keyboard.current.leftArrowKey.wasPressedThisFrame || Keyboard.current.qKey.wasPressedThisFrame)
            {
                OnPrevWeaponClicked();
            }
            if (Keyboard.current.rightArrowKey.wasPressedThisFrame || Keyboard.current.eKey.wasPressedThisFrame || Keyboard.current.rKey.wasPressedThisFrame)
            {
                OnNextWeaponClicked();
            }

            if (Keyboard.current.mKey.wasPressedThisFrame)
            {
                ReturnToMainMenu();
            }
        }

        private void HookUI()
        {
            if (btnPrevWeapon != null) btnPrevWeapon.onClick.AddListener(OnPrevWeaponClicked);
            if (btnNextWeapon != null) btnNextWeapon.onClick.AddListener(OnNextWeaponClicked);
            if (btnDirectToRange != null) btnDirectToRange.onClick.AddListener(OnProceedToShootingRange);
            if (btnReturnToMainMenu != null) btnReturnToMainMenu.onClick.AddListener(ReturnToMainMenu);
            if (btnProceedToShootingRange != null) btnProceedToShootingRange.onClick.AddListener(OnProceedToShootingRange);
            if (btnResetAssembly != null) btnResetAssembly.onClick.AddListener(ResetAssembly);
        }

        public void OnPrevWeaponClicked()
        {
            if (availableWeapons.Count == 0) return;
            int nextIdx = (currentWeaponIndex - 1 + availableWeapons.Count) % availableWeapons.Count;
            SwitchWeapon(nextIdx);
        }

        public void OnNextWeaponClicked()
        {
            if (availableWeapons.Count == 0) return;
            int nextIdx = (currentWeaponIndex + 1) % availableWeapons.Count;
            SwitchWeapon(nextIdx);
        }

        public void SwitchWeapon(int index)
        {
            if (index < 0 || index >= availableWeapons.Count) return;
            currentWeaponIndex = index;
            PlaySound(snapClip, 1.2f);

            var player = FindAnyObjectByType<AssemblyPlayerController>();
            bool inShootingRange = (player != null && player.transform.position.x > 1.6f) || IsDirectRangeMode;

            if (inShootingRange)
            {
                var curW = availableWeapons[currentWeaponIndex];
                EquipFunctionalWeaponToPlayer(curW);
                if (Shooting.ShootingRangeManager.Instance != null)
                {
                    Shooting.ShootingRangeManager.Instance.UnlockRange(curW.weaponName, true);
                    Shooting.ShootingRangeManager.Instance.ResetScore();
                }
                if (guidanceArrow != null) guidanceArrow.SetVisible(false);

                if (txtWeaponTitle != null) txtWeaponTitle.text = $"[POLÍGONO DE TIRO LIBRE] {curW.weaponName.ToUpper()}";
                if (txtStepTitle != null) txtStepTitle.text = $"Arma Activa: {curW.weaponName} ({curW.caliber})";
            }
            else
            {
                currentMode = WorkbenchMode.Assembly;
                LoadWeapon(currentWeaponIndex);
            }
        }

        public void LoadWeapon(int weaponIndex)
        {
            if (weaponIndex < 0 || weaponIndex >= availableWeapons.Count) return;
            var w = availableWeapons[weaponIndex];

            StopAllCoroutines();
            isAssemblyCompleted = false;
            isDisassemblyCompleted = false;
            totalSnappedCount = 0;
            totalDisassembledCount = 0;
            currentStepIndex = 0;

            if (panelCompletion != null) panelCompletion.SetActive(false);

            // Al cargar un arma en modo ensamblaje, bloquear polígono hasta completarla
            if (currentMode == WorkbenchMode.Assembly && !IsDirectRangeMode && Shooting.ShootingRangeManager.Instance != null)
            {
                Shooting.ShootingRangeManager.Instance.LockRange();
            }

            // 1. Limpiar piezas y holograma anteriores
            ClearActiveAssembly();

            // 2. Construir Holograma de Referencia y Sockets
            BuildWeaponHologram(w);

            // 3. Generar Piezas Físicas en la Mesa
            BuildWeaponPiecesOnTable(w);

            // 4. Actualizar UI y Flecha
            UpdateWeaponHeaderUI(w);
            UpdateStepUI();
            UpdateGuidanceArrow();
        }

        private void ClearActiveAssembly()
        {
            var player = UnityEngine.Object.FindAnyObjectByType<AssemblyPlayerController>();
            if (player != null) player.DropHeldPiece();

            foreach (var p in activePieces)
            {
                if (p != null)
                {
                    p.OnSnapped -= HandlePieceSnapped;
                    p.OnUnsnapped -= HandlePieceUnsnapped;
                    p.OnGrabbed -= HandlePieceGrabbed;
                    p.gameObject.SetActive(false);
                    if (Application.isPlaying)
                    {
                        p.transform.SetParent(null);
                        Destroy(p.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(p.gameObject);
                    }
                }
            }
            activePieces.Clear();

            if (piecesContainer != null)
            {
                for (int i = piecesContainer.childCount - 1; i >= 0; i--)
                {
                    var child = piecesContainer.GetChild(i).gameObject;
                    child.SetActive(false);
                    if (Application.isPlaying)
                    {
                        child.transform.SetParent(null);
                        Destroy(child);
                    }
                    else
                    {
                        DestroyImmediate(child);
                    }
                }
            }

            if (hologramContainer != null)
            {
                for (int i = hologramContainer.childCount - 1; i >= 0; i--)
                {
                    var child = hologramContainer.GetChild(i).gameObject;
                    child.SetActive(false);
                    if (Application.isPlaying)
                    {
                        child.transform.SetParent(null);
                        Destroy(child);
                    }
                    else
                    {
                        DestroyImmediate(child);
                    }
                }
            }

            // Si el jugador tenía un arma funcional equipada, removerla al reiniciar/cambiar arma
            var cam = Camera.main;
            if (cam != null)
            {
                var existing = cam.GetComponentInChildren<Shooting.WeaponShootingController>();
                if (existing != null)
                {
                    if (Application.isPlaying) Destroy(existing.gameObject);
                    else DestroyImmediate(existing.gameObject);
                }
            }

            totalSnappedCount = 0;
            totalDisassembledCount = 0;
            currentStepIndex = 0;
            isAssemblyCompleted = false;
            isDisassemblyCompleted = false;
        }

        private GameObject LoadWeaponPrefab(WeaponData w)
        {
            if (w == null) return null;
            GameObject prefab = Resources.Load<GameObject>(w.weaponId);
            if (prefab == null)
            {
                if (w.weaponId == "M4A1") prefab = Resources.Load<GameObject>("M4_8");
                else if (w.weaponId == "UZI") prefab = Resources.Load<GameObject>("Uzi");
            }
#if UNITY_EDITOR
            if (prefab == null && !string.IsNullOrEmpty(w.fbxPath))
            {
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(w.fbxPath);
            }
#endif
            return prefab;
        }

        private void BuildWeaponHologram(WeaponData w)
        {
            if (hologramContainer == null) return;

            hologramContainer.position = w.hologramOffset;
            hologramContainer.rotation = Quaternion.Euler(w.hologramEuler);
            hologramContainer.localScale = Vector3.one * w.modelScale;

            // Cargar modelo FBX o Prefab desde Resources
            GameObject prefab = LoadWeaponPrefab(w);
            if (prefab != null)
            {
                var ghost = Instantiate(prefab, hologramContainer);
                ghost.name = "Ghost_" + w.weaponId;
                ghost.transform.localPosition = Vector3.zero;
                ghost.transform.localRotation = Quaternion.identity;
                ghost.transform.localScale = Vector3.one;

                foreach (var mr in ghost.GetComponentsInChildren<MeshRenderer>())
                {
                    mr.sharedMaterial = hologramMaterial;
                }
                foreach (var col in ghost.GetComponentsInChildren<Collider>())
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }

                // En modo desarme, el arma real está ensamblada con sus piezas físicas,
                // por lo que ocultamos el fantasma translúcido para apreciar el arma metálica real
                if (currentMode == WorkbenchMode.Disassembly)
                {
                    ghost.SetActive(false);
                }
            }

            // Crear Sockets para cada pieza
            foreach (var part in w.parts)
            {
                var socketGo = new GameObject("Socket_" + part.partId);
                socketGo.transform.SetParent(hologramContainer, false);
                socketGo.transform.localPosition = part.socketLocalPos;
                socketGo.transform.localRotation = Quaternion.Euler(part.socketLocalRot);

                // Anclaje luminoso
                var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sphere.name = "Anchor_Glow";
                sphere.transform.SetParent(socketGo.transform, false);
                sphere.transform.localPosition = Vector3.zero;
                sphere.transform.localScale = Vector3.one * 0.02f;
                var sphereCol = sphere.GetComponent<Collider>();
                if (sphereCol != null)
                {
                    if (Application.isPlaying) Destroy(sphereCol);
                    else DestroyImmediate(sphereCol);
                }
                if (socketGlowMaterial != null)
                {
                    sphere.GetComponent<MeshRenderer>().sharedMaterial = socketGlowMaterial;
                }
            }
        }

        private void BuildWeaponPiecesOnTable(WeaponData w)
        {
            if (piecesContainer == null) return;

            GameObject prefab = LoadWeaponPrefab(w);

            foreach (var part in w.parts)
            {
                var pieceGo = new GameObject("Piece_" + part.partId);
                pieceGo.transform.SetParent(piecesContainer, false);
                pieceGo.transform.localPosition = part.tableLocalPos;
                pieceGo.transform.localRotation = Quaternion.Euler(part.tableLocalRot);
                pieceGo.transform.localScale = Vector3.one * w.modelScale;

                var mf = pieceGo.AddComponent<MeshFilter>();
                var mr = pieceGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = gunMaterial;

                // Buscar la submalla correspondiente (desde prefab o AssetDatabase)
                var mesh = FindSubmesh(prefab, w.fbxPath, part.meshName);
                if (mesh != null) mf.sharedMesh = mesh;

                // Collider ajustado con un tamaño mínimo cómodo para agarre táctil o raycast en VR
                var col = pieceGo.AddComponent<BoxCollider>();
                if (mesh != null)
                {
                    col.center = mesh.bounds.center;
                    Vector3 sz = mesh.bounds.size;
                    sz.x = Mathf.Max(sz.x, 0.12f);
                    sz.y = Mathf.Max(sz.y, 0.12f);
                    sz.z = Mathf.Max(sz.z, 0.12f);
                    col.size = sz;
                }
                else
                {
                    col.size = new Vector3(0.14f, 0.14f, 0.14f);
                }

                // Rigidbody
                var rb = pieceGo.AddComponent<Rigidbody>();
                rb.mass = 0.5f;
                rb.isKinematic = true;
                rb.collisionDetectionMode = CollisionDetectionMode.Continuous;

                // AssemblyPiece component
                var pieceComp = pieceGo.AddComponent<AssemblyPiece>();
                pieceComp.pieceId = part.partId;
                pieceComp.displayName = part.displayName;
                pieceComp.functionDescription = part.functionDescription;
                pieceComp.snapThresholdDistance = 0.28f;

                // Vincular su socket de destino
                var socketTrans = hologramContainer.Find("Socket_" + part.partId);
                pieceComp.targetSocket = socketTrans;
                pieceComp.SetInitialTransform(pieceGo.transform.position, pieceGo.transform.rotation);

                // Audio de desarme / extracción y eventos
                pieceComp.unsnapAudioClip = LoadPieceUnsnapClip(w.weaponId, part.partId);
                pieceComp.OnSnapped += HandlePieceSnapped;
                pieceComp.OnUnsnapped += HandlePieceUnsnapped;
                pieceComp.OnGrabbed += HandlePieceGrabbed;

                activePieces.Add(pieceComp);

                // En MODO DESARME: Cada pieza inicia encastrada en su posición en el arma completa
                if (currentMode == WorkbenchMode.Disassembly)
                {
                    pieceComp.SnapToSocketImmediate();
                }
            }

            if (currentMode == WorkbenchMode.Disassembly)
            {
                totalSnappedCount = activePieces.Count;
                totalDisassembledCount = 0;
            }
            else
            {
                totalSnappedCount = 0;
                totalDisassembledCount = 0;
            }
            FindNextPendingStep();
        }

        private AudioClip LoadPieceUnsnapClip(string weaponId, string partId)
        {
            string p = partId.ToLower();
            string resourceAudio = "";
            if (p.Contains("mag"))
            {
                resourceAudio = (weaponId == "M1911" || weaponId == "UZI")
                    ? "Audio/sfx_wpn_hgn_reload_02_magOut"
                    : "Audio/sfx_wpn_ar_reload_01_magOut";
            }
            else if (p.Contains("slide") || p.Contains("bolt"))
            {
                resourceAudio = (weaponId == "M1911")
                    ? "Audio/sfx_wpn_hgn_reload_01_slideLock"
                    : "Audio/sfx_wpn_ar_reload_04_charge";
            }
            else if (p.Contains("sight") || p.Contains("stock"))
            {
                resourceAudio = "Audio/sfx_wpn_ar_foley_equip_01";
            }
            else
            {
                resourceAudio = "Audio/sfx_wpn_hgn_foley_aim_02";
            }

            AudioClip clip = Resources.Load<AudioClip>(resourceAudio);
            if (clip != null) return clip;

#if UNITY_EDITOR
            if (p.Contains("mag"))
            {
                return weaponId == "M1911" || weaponId == "UZI"
                    ? UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_02_magOut.wav")
                    : UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_01_magOut.wav");
            }
            if (p.Contains("slide") || p.Contains("bolt"))
            {
                return weaponId == "M1911"
                    ? UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/FreeWeaponSFX_v1.1/Handgun/Reload/sfx_wpn_hgn_reload_01_slideLock.wav")
                    : UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Reload/sfx_wpn_ar_reload_04_charge.wav");
            }
            if (p.Contains("sight") || p.Contains("stock"))
            {
                return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/FreeWeaponSFX_v1.1/AssaultRifle/Foley/sfx_wpn_ar_foley_equip_01.wav");
            }
            return UnityEditor.AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/FreeWeaponSFX_v1.1/Handgun/Foley/sfx_wpn_hgn_foley_aim_02.wav");
#else
            return null;
#endif
        }

        private Mesh FindSubmesh(GameObject prefab, string fbxPath, string meshName)
        {
            if (prefab != null)
            {
                foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh != null && mf.sharedMesh.name == meshName)
                    {
                        return mf.sharedMesh;
                    }
                }
            }
#if UNITY_EDITOR
            if (!string.IsNullOrEmpty(fbxPath))
            {
                var assets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(fbxPath);
                foreach (var a in assets)
                {
                    if (a is Mesh m && m.name == meshName) return m;
                }
            }
#endif
            return null;
        }

        private void HandlePieceGrabbed(AssemblyPiece piece)
        {
            if (piece == null || isAssemblyCompleted || isDisassemblyCompleted) return;
            if (guidanceArrow != null && piece.targetSocket != null)
            {
                guidanceArrow.SetTargets(piece.transform, piece.targetSocket);
                guidanceArrow.SetVisible(true);
            }
        }

        private void HandlePieceSnapped(AssemblyPiece piece)
        {
            totalSnappedCount++;
            PlaySound(snapClip, 1.0f);

            AssemblyPlayerController.TriggerHaptic(UnityEngine.XR.XRNode.RightHand, 0.7f, 0.12f);
            AssemblyPlayerController.TriggerHaptic(UnityEngine.XR.XRNode.LeftHand, 0.7f, 0.12f);

            FindNextPendingStep();
            UpdateStepUI();
            UpdateGuidanceArrow();

            if (currentMode == WorkbenchMode.Assembly && totalSnappedCount >= activePieces.Count)
            {
                StartCoroutine(CompleteAssemblySequence());
            }
        }

        private void HandlePieceUnsnapped(AssemblyPiece piece)
        {
            if (piece == null) return;

            totalDisassembledCount++;
            if (totalSnappedCount > 0) totalSnappedCount--;

            AssemblyPlayerController.TriggerHaptic(UnityEngine.XR.XRNode.RightHand, 0.8f, 0.15f);
            AssemblyPlayerController.TriggerHaptic(UnityEngine.XR.XRNode.LeftHand, 0.8f, 0.15f);

            FindNextPendingStep();
            UpdateStepUI();
            UpdateGuidanceArrow();

            if (currentMode == WorkbenchMode.Disassembly && totalDisassembledCount >= activePieces.Count)
            {
                StartCoroutine(CompleteDisassemblySequence());
            }
        }

        private IEnumerator CompleteDisassemblySequence()
        {
            isDisassemblyCompleted = true;
            if (guidanceArrow != null) guidanceArrow.SetVisible(false);

            yield return new WaitForSeconds(0.4f);
            PlaySound(completionChimeClip, 1.2f);

            if (panelCompletion != null) panelCompletion.SetActive(true);
            var curW = availableWeapons[currentWeaponIndex];
            if (txtCompletionTitle != null)
            {
                txtCompletionTitle.text = $"[!] DESARME DE CAMPAÑA DE {curW.weaponName.ToUpper()} COMPLETADO AL 100%\nHas extraído y reconocido todos los componentes mecánicos del arma.";
            }

            if (Shooting.ShootingRangeManager.Instance != null)
            {
                Shooting.ShootingRangeManager.Instance.UnlockRange(curW.weaponName);
            }
        }

        private void FindNextPendingStep()
        {
            for (int i = 0; i < activePieces.Count; i++)
            {
                if (activePieces[i] != null)
                {
                    if (currentMode == WorkbenchMode.Disassembly && activePieces[i].IsSnapped)
                    {
                        currentStepIndex = i;
                        return;
                    }
                    else if (currentMode == WorkbenchMode.Assembly && !activePieces[i].IsSnapped)
                    {
                        currentStepIndex = i;
                        return;
                    }
                }
            }
            currentStepIndex = activePieces.Count;
        }

        private void UpdateWeaponHeaderUI(WeaponData w)
        {
            if (txtWeaponTitle != null)
            {
                string modeTag = currentMode == WorkbenchMode.Disassembly ? "<color=#00FFAA>[MODO DESARME]</color>" : "<color=#38B6FF>[MODO ARMAR]</color>";
                txtWeaponTitle.text = $"{w.weaponName.ToUpper()}  [{w.caliber}]  {modeTag}";
            }
        }

        private void UpdateStepUI()
        {
            if (isAssemblyCompleted || isDisassemblyCompleted) return;

            if (currentStepIndex < activePieces.Count)
            {
                var cur = activePieces[currentStepIndex];
                if (currentMode == WorkbenchMode.Disassembly)
                {
                    if (txtStepCounter != null)
                    {
                        txtStepCounter.text = $"MODO DESARME: {totalDisassembledCount} DE {activePieces.Count} PIEZAS DESMONTADAS";
                    }
                    if (txtStepTitle != null)
                    {
                        txtStepTitle.text = $"Desmontar: {cur.displayName}";
                    }
                    if (txtStepDescription != null)
                    {
                        txtStepDescription.text = $"Sujeta con mando Quest 3 (Grip / Trigger) y retira: {cur.functionDescription}";
                    }
                }
                else
                {
                    if (txtStepCounter != null)
                    {
                        txtStepCounter.text = $"MODO ARMAR: {totalSnappedCount} DE {activePieces.Count} PIEZAS ACOPLADAS";
                    }
                    if (txtStepTitle != null)
                    {
                        txtStepTitle.text = $"Acoplar: {cur.displayName}";
                    }
                    if (txtStepDescription != null)
                    {
                        txtStepDescription.text = cur.functionDescription;
                    }
                }

                if (txtControlsHint != null)
                {
                    txtControlsHint.text = "[Mando Quest 3: Grip / Trigger] Agarrar / Desarmar | [X] Alternar Armar/Desarmar | [1-4] Arma";
                }
            }
        }

        private void UpdateGuidanceArrow()
        {
            if (guidanceArrow == null) return;

            if (isAssemblyCompleted || isDisassemblyCompleted || currentStepIndex >= activePieces.Count)
            {
                guidanceArrow.SetVisible(false);
                return;
            }

            var nextPiece = activePieces[currentStepIndex];
            if (nextPiece != null)
            {
                if (currentMode == WorkbenchMode.Disassembly)
                {
                    var mat = GameObject.Find("Armorer_Disassembly_Mat");
                    Transform targetMat = mat != null ? mat.transform : piecesContainer;
                    guidanceArrow.SetTargets(nextPiece.transform, targetMat);
                    guidanceArrow.SetVisible(true);
                }
                else if (nextPiece.targetSocket != null)
                {
                    guidanceArrow.SetTargets(nextPiece.transform, nextPiece.targetSocket);
                    guidanceArrow.SetVisible(true);
                }
            }
            else
            {
                guidanceArrow.SetVisible(false);
            }
        }

        private IEnumerator CompleteAssemblySequence()
        {
            isAssemblyCompleted = true;
            if (guidanceArrow != null) guidanceArrow.SetVisible(false);

            yield return new WaitForSeconds(0.4f);
            PlaySound(slideRackClip, 1.0f);

            yield return new WaitForSeconds(0.6f);
            PlaySound(completionChimeClip, 1.2f);

            if (panelCompletion != null) panelCompletion.SetActive(true);
            var curW = availableWeapons[currentWeaponIndex];
            if (txtCompletionTitle != null)
            {
                txtCompletionTitle.text = $"[!] ENSAMBLAJE DE {curW.weaponName.ToUpper()} COMPLETADO\nAcceso al Polígono de Tiro Desbloqueado";
            }

            // Desbloquear el Polígono Integrado (el arma funcional se equipa al ingresar o pulsar "Acceder al Polígono")
            if (Shooting.ShootingRangeManager.Instance != null)
            {
                Shooting.ShootingRangeManager.Instance.UnlockRange(curW.weaponName);
            }
        }

        public void EquipActiveWeapon()
        {
            if (availableWeapons != null && currentWeaponIndex >= 0 && currentWeaponIndex < availableWeapons.Count)
            {
                var curW = availableWeapons[currentWeaponIndex];
                var cam = Camera.main;
                if (cam != null)
                {
                    var existing = cam.transform.Find("Equipped_" + curW.weaponId);
                    if (existing == null)
                    {
                        EquipFunctionalWeaponToPlayer(curW);
                    }
                }
            }
        }

        public void EquipFunctionalWeaponToPlayer(WeaponData w)
        {
            UnequipFunctionalWeapon();

            GameObject prefab = LoadWeaponPrefab(w);
            if (prefab == null) return;

            // 1. Contenedor Raíz del arma funcional
            var gunGo = new GameObject("Equipped_" + w.weaponId);

            // 2. Modelo visual dentro de la raíz, rotado 180° en Y para que el cañón apunte hacia +Z (transform.forward)
            var visualGo = Instantiate(prefab, gunGo.transform);
            visualGo.name = "Model_" + w.weaponId;
            visualGo.transform.localPosition = Vector3.zero;
            visualGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            visualGo.transform.localScale = Vector3.one * (w.modelScale * 0.70f);

            // 3. Destruir colliders o rigidbodies heredados del prefab de manera inmediata
            foreach (var col in visualGo.GetComponentsInChildren<Collider>()) DestroyImmediate(col);
            foreach (var rb in visualGo.GetComponentsInChildren<Rigidbody>()) DestroyImmediate(rb);
            foreach (var mr in visualGo.GetComponentsInChildren<MeshRenderer>())
            {
                if (gunMaterial != null) mr.sharedMaterial = gunMaterial;
            }

            // 4. Agregar el controlador de disparo y configurar balística
            var shootCtrl = gunGo.AddComponent<Shooting.WeaponShootingController>();
            int cap = w.weaponId == "M1911" ? 7 : (w.weaponId == "UZI" ? 25 : 30);
            float rate = w.weaponId == "UZI" ? 0.075f : (w.weaponId == "M4A1" ? 0.088f : (w.weaponId == "AK74" ? 0.098f : 0.18f));
            bool canAuto = w.weaponId != "M1911";
            var initialMode = canAuto ? Shooting.WeaponFireMode.FullAuto : Shooting.WeaponFireMode.SemiAuto;
            shootCtrl.SetupWeapon(w.weaponId, w.weaponName, w.caliber, cap, 50f, rate, canAuto, initialMode);

            // 5. Vincular a mano derecha en VR o cámara en Desktop
            var rig = GameObject.Find("XR_Assembly_PlayerRig") ?? GameObject.Find("XR_Origin_Rig");
            Transform rightHand = rig != null ? (rig.transform.Find("RightHand_OculusTouch") ?? rig.transform.Find("RightHand_Visual")) : null;

            if (rightHand != null)
            {
                shootCtrl.EquipToHand(rightHand);
            }
            else
            {
                var cam = Camera.main;
                if (cam != null)
                {
                    gunGo.transform.SetParent(cam.transform, false);
                    gunGo.transform.localPosition = new Vector3(0.18f, -0.16f, 0.38f);
                    gunGo.transform.localRotation = Quaternion.identity;
                }
            }
        }

        public void OnProceedToShootingRange()
        {
            PlaySound(snapClip, 1.0f);
            if (panelCompletion != null) panelCompletion.SetActive(false);
            if (guidanceArrow != null) guidanceArrow.SetVisible(false);

            // Asegurar que el arma activa esté equipada en el jugador
            EquipActiveWeapon();

            // Desbloquear el polígono de tiro y semáforo si no lo estaba
            if (Shooting.ShootingRangeManager.Instance != null && availableWeapons != null && currentWeaponIndex < availableWeapons.Count)
            {
                Shooting.ShootingRangeManager.Instance.UnlockRange(availableWeapons[currentWeaponIndex].weaponName);
            }

            // Teleportar al jugador al Puesto B detrás de la línea de tiro de seguridad (carril central X=4.6, Z=4.2)
            var player = FindAnyObjectByType<AssemblyPlayerController>();
            if (player != null)
            {
                player.TeleportTo(new Vector3(4.6f, 0f, 4.2f), 0f, 0f);
            }
        }

        public void UnequipFunctionalWeapon()
        {
            var cam = Camera.main;
            if (cam != null)
            {
                for (int i = cam.transform.childCount - 1; i >= 0; i--)
                {
                    var child = cam.transform.GetChild(i);
                    if (child.name.StartsWith("Equipped_") || child.GetComponent<Shooting.WeaponShootingController>() != null)
                    {
                        child.gameObject.SetActive(false);
                        if (Application.isPlaying) Destroy(child.gameObject);
                        else DestroyImmediate(child.gameObject);
                    }
                }
            }

            // Buscar también cualquier arma funcional que haya sido equipada en las manos VR o soltada en la escena
            var allShootingControllers = FindObjectsByType<Shooting.WeaponShootingController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allShootingControllers.Length; i++)
            {
                if (allShootingControllers[i] != null)
                {
                    allShootingControllers[i].gameObject.SetActive(false);
                    if (Application.isPlaying) Destroy(allShootingControllers[i].gameObject);
                    else DestroyImmediate(allShootingControllers[i].gameObject);
                }
            }
        }

        public void OnReturnToWorkbench()
        {
            PlaySound(snapClip, 1.0f);
            UnequipFunctionalWeapon();

            // Teleportar al jugador frente al Banco de Trabajo de Ensamble (X=0, Z=0)
            var player = FindAnyObjectByType<AssemblyPlayerController>();
            if (player != null)
            {
                player.TeleportTo(new Vector3(0f, 0f, 0f), 0f, 15f);
            }
        }

        public void ReturnToMainMenu()
        {
            PlaySound(snapClip, 1.0f);
            UnequipFunctionalWeapon();

            // Carga segura y robusta de la escena MainMenu para Oculus Quest 3
            try
            {
                UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[WeaponAssembly] Error cargando 'MainMenu': {ex.Message}. Intentando ruta completa o índice...");
                try
                {
                    UnityEngine.SceneManagement.SceneManager.LoadScene("Assets/Scenes/MainMenu.unity");
                }
                catch
                {
                    UnityEngine.SceneManagement.SceneManager.LoadScene(0);
                }
            }
        }

        public void ResetAssembly()
        {
            LoadWeapon(currentWeaponIndex);
        }

        private void PlaySound(AudioClip clip, float pitch = 1.0f)
        {
            if (clip != null && audioSource != null)
            {
                audioSource.pitch = pitch;
                audioSource.PlayOneShot(clip);
            }
        }

        #region Weapons Data Initialization
        public void ForceReinitializeDefaultWeapons()
        {
            availableWeapons.Clear();
            InitializeDefaultWeaponsIfEmpty();
        }

        public void InitializeDefaultWeaponsIfEmpty()
        {
            if (availableWeapons.Count > 0) return;

            // 1. M1911 Pistol
            var m1911 = new WeaponData {
                weaponId = "M1911",
                weaponName = "Pistola Colt M1911",
                caliber = ".45 ACP",
                fbxPath = "Assets/Low Poly Weapons VOL.1/Models/M1911.fbx",
                modelScale = 1.9f,
                hologramOffset = new Vector3(0f, 1.48f, 1.42f),
                hologramEuler = new Vector3(0f, 85f, -8f)
            };
            m1911.parts.Add(new WeaponPartData {
                partId = "Frame", displayName = "Armazón (Frame)", meshName = "M1911",
                functionDescription = "Estructura principal que aloja el cargador, gatillo y guías de corredera.",
                tableLocalPos = new Vector3(-0.05f, 1.075f, 0.06f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = Vector3.zero, socketLocalRot = Vector3.zero
            });
            m1911.parts.Add(new WeaponPartData {
                partId = "Slide", displayName = "Corredera (Slide)", meshName = "Slide",
                functionDescription = "Aloja la aguja percutora, extrae vainas y alimenta nuevos cartuchos.",
                tableLocalPos = new Vector3(-0.45f, 1.075f, 0.06f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = new Vector3(0f, 0.01f, -0.14f), socketLocalRot = Vector3.zero
            });
            m1911.parts.Add(new WeaponPartData {
                partId = "Trigger", displayName = "Gatillo (Trigger)", meshName = "Trigger",
                functionDescription = "Acciona el fiador interno para liberar el martillo percutor.",
                tableLocalPos = new Vector3(-0.15f, 1.075f, -0.14f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, -0.02f, -0.01f), socketLocalRot = Vector3.zero
            });
            m1911.parts.Add(new WeaponPartData {
                partId = "Hammer", displayName = "Martillo (Hammer)", meshName = "Hammer",
                functionDescription = "Transmite la energía cinética del resorte principal al percutor.",
                tableLocalPos = new Vector3(0.12f, 1.13f, -0.14f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.04f, 0.05f), socketLocalRot = Vector3.zero
            });
            m1911.parts.Add(new WeaponPartData {
                partId = "Magazine", displayName = "Cargador (Magazine)", meshName = "Magazin",
                functionDescription = "Almacena los cartuchos .45 ACP y los eleva hacia la recámara.",
                tableLocalPos = new Vector3(0.42f, 1.075f, -0.02f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = new Vector3(0f, -0.05f, 0.05f), socketLocalRot = new Vector3(339.32f, 0f, 0f)
            });
            availableWeapons.Add(m1911);

            // 2. M4A1 Carbine
            var m4 = new WeaponData {
                weaponId = "M4A1",
                weaponName = "Carabina M4A1",
                caliber = "5.56x45mm NATO",
                fbxPath = "Assets/Low Poly Weapons VOL.1/Models/M4_8.fbx",
                modelScale = 1.35f,
                hologramOffset = new Vector3(0f, 1.50f, 1.42f),
                hologramEuler = new Vector3(0f, 85f, -8f)
            };
            m4.parts.Add(new WeaponPartData {
                partId = "Receiver", displayName = "Cajón y Cañón (Upper & Lower)", meshName = "M4_8",
                functionDescription = "Estructura central con cañón estriado, recámara y sistema de gases.",
                tableLocalPos = new Vector3(0.00f, 1.075f, 0.10f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = Vector3.zero, socketLocalRot = Vector3.zero
            });
            m4.parts.Add(new WeaponPartData {
                partId = "Bolt", displayName = "Cerrojo Rotativo (Bolt Carrier)", meshName = "Bolt",
                functionDescription = "Bloquea la recámara y extrae los casquillos disparados.",
                tableLocalPos = new Vector3(-0.45f, 1.075f, -0.12f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.08f, 0.16f), socketLocalRot = Vector3.zero
            });
            m4.parts.Add(new WeaponPartData {
                partId = "Mag", displayName = "Cargador STANAG (30 Cartuchos)", meshName = "Mag",
                functionDescription = "Cargador reglamentario de alta capacidad para munición 5.56 NATO.",
                tableLocalPos = new Vector3(0.45f, 1.075f, -0.07f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = Vector3.zero, socketLocalRot = Vector3.zero
            });
            m4.parts.Add(new WeaponPartData {
                partId = "Sight", displayName = "Mira Frontal Táctica (Front Sight)", meshName = "Sight",
                functionDescription = "Punto de mira frontal para adquisición rápida de objetivos.",
                tableLocalPos = new Vector3(-0.35f, 1.075f, 0.13f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.09f, -0.20f), socketLocalRot = new Vector3(270f, 0f, 0f)
            });
            m4.parts.Add(new WeaponPartData {
                partId = "Trigger", displayName = "Mecanismo de Gatillo (Trigger)", meshName = "Trigger",
                functionDescription = "Controla la cadencia de fuego y la liberación del martillo.",
                tableLocalPos = new Vector3(0.15f, 1.075f, -0.16f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.01f, 0.09f), socketLocalRot = Vector3.zero
            });
            availableWeapons.Add(m4);

            // 3. AK-74 Assault Rifle
            var ak74 = new WeaponData {
                weaponId = "AK74",
                weaponName = "Fusil de Asalto AK-74",
                caliber = "5.45x39mm",
                fbxPath = "Assets/Low Poly Weapons VOL.1/Models/AK74.fbx",
                modelScale = 1.35f,
                hologramOffset = new Vector3(0f, 1.50f, 1.42f),
                hologramEuler = new Vector3(0f, 85f, -8f)
            };
            ak74.parts.Add(new WeaponPartData {
                partId = "Receiver", displayName = "Cajón de Mecanismos y Cañón", meshName = "AK74",
                functionDescription = "Estructura de acero forjado con cilindro de gases y culata de polímero.",
                tableLocalPos = new Vector3(0.00f, 1.075f, 0.10f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = Vector3.zero, socketLocalRot = Vector3.zero
            });
            ak74.parts.Add(new WeaponPartData {
                partId = "Bolt", displayName = "Portacerrojo con Pistón de Gases", meshName = "Bolt",
                functionDescription = "Pistón de carrera larga acoplado directamente al cerrojo rotativo.",
                tableLocalPos = new Vector3(-0.45f, 1.075f, -0.12f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.01f, -0.05f), socketLocalRot = Vector3.zero
            });
            ak74.parts.Add(new WeaponPartData {
                partId = "Mag", displayName = "Cargador Curvo Banana (30 T.)", meshName = "Mag",
                functionDescription = "Cargador curvo característico de baquelita reforzada para calibre 5.45mm.",
                tableLocalPos = new Vector3(0.45f, 1.075f, -0.07f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = Vector3.zero, socketLocalRot = Vector3.zero
            });
            ak74.parts.Add(new WeaponPartData {
                partId = "Trigger", displayName = "Gatillo y Fiador (Trigger)", meshName = "Trigger",
                functionDescription = "Conjunto de disparo robusto diseñado para máxima confiabilidad.",
                tableLocalPos = new Vector3(0.12f, 1.075f, -0.16f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = Vector3.zero, socketLocalRot = Vector3.zero
            });
            availableWeapons.Add(ak74);

            // 4. UZI Submachine Gun
            var uzi = new WeaponData {
                weaponId = "UZI",
                weaponName = "Subfusil UZI",
                caliber = "9x19mm Parabellum",
                fbxPath = "Assets/Low Poly Weapons VOL.1/Models/Uzi.fbx",
                modelScale = 1.6f,
                hologramOffset = new Vector3(0f, 1.48f, 1.42f),
                hologramEuler = new Vector3(0f, 85f, -8f)
            };
            uzi.parts.Add(new WeaponPartData {
                partId = "Receiver", displayName = "Cajón y Empuñadura (Receiver)", meshName = "Uzi",
                functionDescription = "Cajón de chapa estampada con cargador insertado en la empuñadura central.",
                tableLocalPos = new Vector3(0.00f, 1.075f, 0.06f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = Vector3.zero, socketLocalRot = Vector3.zero
            });
            uzi.parts.Add(new WeaponPartData {
                partId = "Bolt", displayName = "Cerrojo Telescópico (Telescoping Bolt)", meshName = "Bolt",
                functionDescription = "Cerrojo que envuelve la recámara para reducir la longitud total del arma.",
                tableLocalPos = new Vector3(-0.40f, 1.075f, -0.12f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.03f, 0.02f), socketLocalRot = Vector3.zero
            });
            uzi.parts.Add(new WeaponPartData {
                partId = "Magazine", displayName = "Cargador Recto (25 Cartuchos 9mm)", meshName = "Magazin",
                functionDescription = "Se aloja en el interior de la empuñadura facilitando la recarga a ciegas.",
                tableLocalPos = new Vector3(0.40f, 1.075f, -0.07f), tableLocalRot = new Vector3(0f, 90f, 90f),
                socketLocalPos = new Vector3(0f, 0.01f, 0.02f), socketLocalRot = Vector3.zero
            });
            uzi.parts.Add(new WeaponPartData {
                partId = "Stock", displayName = "Culata Plegable de Acero (Folding Stock)", meshName = "Stock",
                functionDescription = "Culata extensible que proporciona apoyo al hombro para disparos estables.",
                tableLocalPos = new Vector3(-0.35f, 1.075f, 0.13f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.02f, 0.15f), socketLocalRot = Vector3.zero
            });
            uzi.parts.Add(new WeaponPartData {
                partId = "Trigger", displayName = "Gatillo y Selector de Tiro", meshName = "Trigger",
                functionDescription = "Selector de modo de tiro: Seguro, Semiautomático y Ráfaga automática.",
                tableLocalPos = new Vector3(0.10f, 1.075f, -0.16f), tableLocalRot = new Vector3(0f, 90f, 0f),
                socketLocalPos = new Vector3(0f, 0.01f, -0.02f), socketLocalRot = Vector3.zero
            });
            availableWeapons.Add(uzi);
        }
        #endregion

        #region Procedural Audio Generators
        private AudioClip CreateMechanicalSnapClip()
        {
            int sampleRate = 44100;
            int length = (int)(sampleRate * 0.12f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float envelope = Mathf.Exp(-t * 65f);
                float click = Mathf.Sin(2f * Mathf.PI * 1850f * t);
                float sub = Mathf.Sin(2f * Mathf.PI * 420f * t) * 0.4f;
                float noise = (UnityEngine.Random.value * 2f - 1f) * 0.25f;
                data[i] = (click + sub + noise) * envelope * 0.85f;
            }
            var clip = AudioClip.Create("SnapClick", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private AudioClip CreateSlideRackClip()
        {
            int sampleRate = 44100;
            int length = (int)(sampleRate * 0.45f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float env1 = Mathf.Exp(-Mathf.Abs(t - 0.08f) * 45f);
                float env2 = Mathf.Exp(-Mathf.Abs(t - 0.26f) * 55f);
                float metal1 = Mathf.Sin(2f * Mathf.PI * 920f * t) * env1;
                float metal2 = Mathf.Sin(2f * Mathf.PI * 1450f * t) * env2;
                float scrape = (UnityEngine.Random.value * 2f - 1f) * (env1 * 0.3f + env2 * 0.4f);
                data[i] = (metal1 + metal2 + scrape) * 0.9f;
            }
            var clip = AudioClip.Create("SlideRack", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private AudioClip CreateCompletionChimeClip()
        {
            int sampleRate = 44100;
            int length = (int)(sampleRate * 0.85f);
            float[] data = new float[length];
            for (int i = 0; i < length; i++)
            {
                float t = (float)i / sampleRate;
                float envelope = Mathf.Exp(-t * 5f);
                float c1 = Mathf.Sin(2f * Mathf.PI * 523.25f * t);
                float c2 = Mathf.Sin(2f * Mathf.PI * 659.25f * t) * 0.8f;
                float c3 = Mathf.Sin(2f * Mathf.PI * 783.99f * t) * 0.9f;
                float c4 = Mathf.Sin(2f * Mathf.PI * 1046.50f * t) * 0.7f;
                data[i] = (c1 + c2 + c3 + c4) * 0.25f * envelope;
            }
            var clip = AudioClip.Create("CompletionChime", length, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
        #endregion
    }
}
