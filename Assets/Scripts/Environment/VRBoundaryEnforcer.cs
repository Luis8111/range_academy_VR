using UnityEngine;
using UnityEngine.SceneManagement;
using VRRangeAcademy.Player;
using VRRangeAcademy.Assembly;

namespace VRRangeAcademy.Environment
{
    /// <summary>
    /// Evita que el jugador en VR (Meta Quest 3) atraviese paredes, mesas o elementos
    /// decorativos caminando físicamente en espacio de habitación (roomscale tracking).
    /// 
    /// Soporta tanto el Menú Principal (MainMenu) como el Taller de Despiece y Polígono
    /// de Tiro (WeaponAssembly).
    /// 
    /// Se adjunta al Rig del jugador (XR_Origin_Rig o XR_Assembly_PlayerRig).
    /// NO modifica el diseño visual ni la jugabilidad.
    /// </summary>
    public class VRBoundaryEnforcer : MonoBehaviour
    {
        [Header("Configuración")]
        [Tooltip("Margen interior para evitar que la cámara toque la pared")]
        [SerializeField] private float margin = 0.25f;

        private Camera vrCamera;
        private CharacterController cc;

        private void Start()
        {
            cc = GetComponent<CharacterController>();
            vrCamera = GetComponentInChildren<Camera>();
        }

        private void LateUpdate()
        {
            // Solo actuar en VR (Quest 3), no en modo escritorio
            if (!IsAnyVRPresent()) return;
            if (vrCamera == null) return;

            Vector3 headWorldPos = vrCamera.transform.position;
            Vector3 correction = Vector3.zero;

            string sceneName = SceneManager.GetActiveScene().name;
            if (sceneName == "WeaponAssembly")
            {
                EnforceWeaponAssemblyBoundaries(headWorldPos, ref correction);
            }
            else
            {
                EnforceMainMenuBoundaries(headWorldPos, ref correction);
            }

            // Aplicar corrección desplazando el rig entero
            if (correction.sqrMagnitude > 0.0001f)
            {
                if (cc != null && cc.enabled)
                {
                    cc.enabled = false;
                    transform.position += correction;
                    cc.enabled = true;
                }
                else
                {
                    transform.position += correction;
                }
            }
        }

        private bool IsAnyVRPresent()
        {
            return DesktopPlayerController.IsVRPresent() || AssemblyPlayerController.IsVRPresent();
        }

        private void EnforceMainMenuBoundaries(Vector3 headWorldPos, ref Vector3 correction)
        {
            float minX = -4.6f + margin;
            float maxX = 4.6f - margin;
            float minZ = -2.6f + margin;
            float maxZ = 4.6f - margin;
            float minY = 0f;

            if (headWorldPos.x < minX) correction.x = minX - headWorldPos.x;
            else if (headWorldPos.x > maxX) correction.x = maxX - headWorldPos.x;

            if (headWorldPos.z < minZ) correction.z = minZ - headWorldPos.z;
            else if (headWorldPos.z > maxZ) correction.z = maxZ - headWorldPos.z;

            if (headWorldPos.y < minY) correction.y = minY - headWorldPos.y;

            // Mesa frontal en MainMenu
            if (Mathf.Abs(headWorldPos.x) < 1.35f)
            {
                float benchFrontZ = 0.85f;
                if (headWorldPos.z > benchFrontZ)
                {
                    float benchCorrectionZ = benchFrontZ - headWorldPos.z;
                    if (benchCorrectionZ < correction.z || correction.z == 0f)
                    {
                        correction.z = benchCorrectionZ;
                    }
                }
            }
        }

        private void EnforceWeaponAssemblyBoundaries(Vector3 headWorldPos, ref Vector3 correction)
        {
            float minY = 0f;
            if (headWorldPos.y < minY) correction.y = minY - headWorldPos.y;

            // Determinar si el jugador está en el Taller (X < 1.6m) o en el Polígono de Tiro (X >= 1.6m)
            if (headWorldPos.x < 1.6f)
            {
                // --- ZONA DE TALLER / BANCO DE DESPIECE ---
                // Pared izquierda: X = -7.0m
                float minX = -7.0f + margin;
                if (headWorldPos.x < minX) correction.x = minX - headWorldPos.x;

                // Pared trasera: Z = -5.5m
                float minZ = -5.5f + margin;
                if (headWorldPos.z < minZ) correction.z = minZ - headWorldPos.z;

                // Pared frontal: Z = 5.5m
                float maxZ = 5.5f - margin;
                if (headWorldPos.z > maxZ) correction.z = maxZ - headWorldPos.z;

                // Tabique divisorio con el polígono (X = 1.6m)
                // Hay una puerta de paso en Z entre -0.35m y 1.35m
                bool isAtDoorway = headWorldPos.z >= -0.35f && headWorldPos.z <= 1.35f;
                if (!isAtDoorway)
                {
                    float dividerX = 1.6f - margin;
                    if (headWorldPos.x > dividerX)
                    {
                        correction.x = dividerX - headWorldPos.x;
                    }
                }

                // Mesa Central de Despiece (Central_Assembly_Workbench en Z=1.42m, frontal en Z=0.845m)
                // Impide atravesar el banco de trabajo, el holograma y el HUD con la cabeza
                if (Mathf.Abs(headWorldPos.x) < 1.30f)
                {
                    float benchFrontZ = 0.80f;
                    if (headWorldPos.z > benchFrontZ)
                    {
                        float benchCorrectionZ = benchFrontZ - headWorldPos.z;
                        if (benchCorrectionZ < correction.z || correction.z == 0f)
                        {
                            correction.z = benchCorrectionZ;
                        }
                    }
                }
            }
            else
            {
                // --- ZONA DE POLÍGONO DE TIRO (GALERÍA) ---
                // Pared lateral derecha: X = 7.6m
                float maxX = 7.6f - margin;
                if (headWorldPos.x > maxX) correction.x = maxX - headWorldPos.x;

                // Pared trasera de la galería: Z = -5.5m
                float minZ = -5.5f + margin;
                if (headWorldPos.z < minZ) correction.z = minZ - headWorldPos.z;

                // Barrera frontal del puesto de tiro (mostradores Booth en Z=6.0m):
                // Impide que el jugador atraviese el mostrador y camine hacia el área de blancos (Downrange)
                float firingLineMaxZ = 5.75f - margin;
                if (headWorldPos.z > firingLineMaxZ && headWorldPos.x >= 2.0f && headWorldPos.x <= 7.2f)
                {
                    float boothCorrectionZ = firingLineMaxZ - headWorldPos.z;
                    if (boothCorrectionZ < correction.z || correction.z == 0f)
                    {
                        correction.z = boothCorrectionZ;
                    }
                }

                // Tabique divisorio desde el lado del polígono
                bool isAtDoorway = headWorldPos.z >= -0.35f && headWorldPos.z <= 1.35f;
                if (!isAtDoorway)
                {
                    float dividerX = 1.6f + margin;
                    if (headWorldPos.x < dividerX)
                    {
                        correction.x = dividerX - headWorldPos.x;
                    }
                }
            }
        }
    }
}
