using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRRangeAcademy.Environment
{
    /// <summary>
    /// Garantiza en tiempo de ejecución que todos los objetos de utilería, decoración,
    /// mostradores, dianas y mobiliario tanto de la Escena 1 como de la Escena 2
    /// tengan colliders físicos sólidos y el jugador nunca los traspase.
    /// También ajusta la posición de pantallas diegéticas para evitar recortes en muros.
    /// Limpia la zona de spawn de colisionadores invisibles que bloqueen el movimiento.
    /// </summary>
    public static class EnvironmentCollisionEnforcer
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnforceSceneColliders()
        {
            EnforceCurrentScene();
            SceneManager.sceneLoaded += (scene, mode) => EnforceCurrentScene();
        }

        public static void EnforceCurrentScene()
        {
            // 0. Garantizar colliders en paredes, suelo y techo de la sala
            EnforceRoomStructureColliders();

            // 1. Limpiar la zona de spawn de colisionadores invisibles que bloqueen el movimiento
            ClearSpawnArea();

            // 2. Proteger mesas y bancos de trabajo
            EnforceWorkbenchColliders();

            // 3. Proteger separadores de puestos de tiro y accesos
            EnforceBoothDividers();

            // 4. Proteger todos los props de utilería y decoración (cajas, pallets, bidones, sacos, dianas)
            EnforcePropsColliders();

            // 5. Ajustar pantallas diegéticas para que no atraviesen tabiques
            EnforceScreensAlignment();
        }

        private static void EnforceWorkbenchColliders()
        {
            // 1. Banco Central de la Escena 2 (Taller de Ensamblaje)
            var centralBench = GameObject.Find("Central_Assembly_Workbench");
            if (centralBench != null)
            {
                var bc = centralBench.GetComponent<BoxCollider>();
                if (bc == null) bc = centralBench.AddComponent<BoxCollider>();
                bc.center = new Vector3(0f, 0.525f, 0f);
                bc.size = new Vector3(2.55f, 1.05f, 1.15f);
                bc.enabled = true;

                // Asegurar colliders activos en los props sobre la mesa de trabajo
                var childColliders = centralBench.GetComponentsInChildren<Collider>(true);
                foreach (var c in childColliders)
                {
                    // El tapete no debe bloquear los raycasts hacia las piezas
                    if (c.gameObject.name.Contains("Armorer_Disassembly_Mat") ||
                        c.gameObject.name.Contains("Mat_Cyan_Accent_Border"))
                    {
                        continue;
                    }
                    c.enabled = true;
                }
            }

            // 2. Banco Frontal de la Escena 1 (Menú Principal)
            var frontalBench = GameObject.Find("Workbench_Frontal");
            if (frontalBench != null)
            {
                var bc = frontalBench.GetComponent<BoxCollider>();
                if (bc == null) bc = frontalBench.AddComponent<BoxCollider>();
                bc.center = new Vector3(0f, 0.50f, 0f);
                bc.size = new Vector3(2.50f, 1.00f, 1.05f);
                bc.enabled = true;

                // Asegurar colliders activos en todas las partes del banco (tablero, patas, estante, tornillo)
                var childColliders = frontalBench.GetComponentsInChildren<Collider>(true);
                foreach (var c in childColliders)
                {
                    c.enabled = true;
                }
            }

            // 3. Mostrador / Mesa trasera de almacenamiento (Back_Storage_Counter)
            var backCounter = GameObject.Find("Back_Storage_Counter");
            if (backCounter != null)
            {
                var bc = backCounter.GetComponent<BoxCollider>();
                if (bc == null) bc = backCounter.AddComponent<BoxCollider>();
                bc.enabled = true;
            }

            // 4. Bancos auxiliares en WeaponAssembly (Prop_workbench)
            var allRenderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude);
            foreach (var mr in allRenderers)
            {
                if (mr == null || !mr.enabled) continue;
                if (mr.gameObject.name.Contains("workbench"))
                {
                    var col = mr.gameObject.GetComponent<Collider>();
                    if (col == null)
                    {
                        var bc = mr.gameObject.AddComponent<BoxCollider>();
                        Bounds b = mr.bounds;
                        bc.center = mr.transform.InverseTransformPoint(b.center);
                        Vector3 sz = mr.transform.InverseTransformVector(b.size);
                        bc.size = new Vector3(Mathf.Abs(sz.x), Mathf.Abs(sz.y), Mathf.Abs(sz.z));
                    }
                    else
                    {
                        col.enabled = true;
                    }
                }
            }

            // 5. Repisa lateral de accesorios y granadas (Right_Wall_Shelf)
            var shelf = GameObject.Find("Right_Wall_Shelf");
            if (shelf != null)
            {
                var bc = shelf.GetComponent<BoxCollider>();
                if (bc == null) bc = shelf.AddComponent<BoxCollider>();
                bc.enabled = true;
            }

            // 6. Tableros armeros de pared (Wall Pegboards en ambas escenas)
            string[] pegboards = {
                "Wall_Pegboard", "Rear_Wall_Pegboard_Left", "Rear_Wall_Pegboard_Right",
                "Left_Wall_Pegboard", "Right_Wall_Pegboard",
                "Wall_Gun_Pegboard", "Wall_Gun_Pegboard_Left"
            };
            foreach (var pbName in pegboards)
            {
                var pb = GameObject.Find(pbName);
                if (pb != null)
                {
                    var bc = pb.GetComponent<BoxCollider>();
                    if (bc == null) bc = pb.AddComponent<BoxCollider>();
                    bc.enabled = true;
                }
            }
        }

        private static void EnforceBoothDividers()
        {
            // Separadores acústicos y mostradores de los puestos de tiro en Escena 2
            string[] lanes = { "A", "B", "C" };
            foreach (var lane in lanes)
            {
                var dL = GameObject.Find($"Booth_{lane}_Divider_L");
                if (dL != null)
                {
                    var col = dL.GetComponent<Collider>() ?? dL.AddComponent<BoxCollider>();
                    col.enabled = true;
                }

                var dR = GameObject.Find($"Booth_{lane}_Divider_R");
                if (dR != null)
                {
                    var col = dR.GetComponent<Collider>() ?? dR.AddComponent<BoxCollider>();
                    col.enabled = true;
                }

                var counter = GameObject.Find($"Booth_{lane}_Counter");
                if (counter != null)
                {
                    var col = counter.GetComponent<BoxCollider>() ?? counter.AddComponent<BoxCollider>();
                    // Extender el collider hacia abajo hasta el suelo para impedir que el jugador o armas pasen por debajo
                    col.size = new Vector3(1.5f, 2.1f, 0.65f);
                    col.center = new Vector3(0f, -0.5f, 0f);
                    col.enabled = true;
                }

                var counterBase = GameObject.Find($"Booth_{lane}_CounterBase");
                if (counterBase != null)
                {
                    var col = counterBase.GetComponent<BoxCollider>() ?? counterBase.AddComponent<BoxCollider>();
                    col.enabled = true;
                }
            }

            // Postes del marco de acceso al polígono
            var postL = GameObject.Find("Door_Post_Left");
            if (postL != null && postL.GetComponent<Collider>() == null)
            {
                postL.AddComponent<BoxCollider>();
            }

            var postR = GameObject.Find("Door_Post_Right");
            if (postR != null && postR.GetComponent<Collider>() == null)
            {
                postR.AddComponent<BoxCollider>();
            }
        }

        private static void EnforcePropsColliders()
        {
            // 1. Proteger todos los objetos dentro de los contenedores de decoración de ambas escenas
            string[] decorRoots = {
                "--- DECORATIVE PROPS & WEAPONS (NON-INTERACTIVE) ---", // Escena 1: MainMenu
                "--- ENVIRONMENT (TALLER DESPIECE) ---",               // Escena 2: WeaponAssembly Taller
                "--- SHOOTING GALLERY (POLIGONO INTEGRADO) ---"        // Escena 2: WeaponAssembly Polígono
            };

            foreach (var rootName in decorRoots)
            {
                var decorRoot = GameObject.Find(rootName);
                if (decorRoot == null) continue;

                var allTransforms = decorRoot.GetComponentsInChildren<Transform>(true);
                foreach (var child in allTransforms)
                {
                    if (child == null || !child.gameObject.activeInHierarchy) continue;
                    if (child == decorRoot.transform) continue;

                    // Si es un arma decorativa (Decor_*) o prop (Prop_*), asegurar colisión sólida
                    bool isDecorItem = child.name.StartsWith("Decor_") || child.name.StartsWith("Prop_");
                    if (!isDecorItem) continue;

                    // Habilitar todos los colliders existentes en el objeto y sus hijos
                    var colliders = child.GetComponentsInChildren<Collider>(true);
                    foreach (var c in colliders)
                    {
                        c.enabled = true;
                    }

                    // Si no tiene ningún collider, calcular envolvente a partir de sus Renderers y agregar BoxCollider
                    if (colliders.Length == 0)
                    {
                        var renderers = child.GetComponentsInChildren<Renderer>();
                        if (renderers.Length > 0)
                        {
                            Bounds b = renderers[0].bounds;
                            for (int r = 1; r < renderers.Length; r++)
                            {
                                b.Encapsulate(renderers[r].bounds);
                            }

                            var bc = child.gameObject.AddComponent<BoxCollider>();
                            bc.center = child.InverseTransformPoint(b.center);
                            Vector3 localSize = child.InverseTransformVector(b.size);
                            bc.size = new Vector3(
                                Mathf.Max(0.06f, Mathf.Abs(localSize.x)),
                                Mathf.Max(0.06f, Mathf.Abs(localSize.y)),
                                Mathf.Max(0.06f, Mathf.Abs(localSize.z))
                            );
                        }
                    }
                }
            }

            // 2. Búsqueda y garantía de colisión en todos los objetos decorativos y de utilería en la escena
            string[] propKeywords = {
                "prop", "corner", "decor", "target", "pallet", "canister",
                "sandbag", "mortar", "hedgehog", "howitzer", "dummy", "box",
                "ammo", "workbench", "barrel", "m2_50cal", "ak74", "m4",
                "bennelli", "uzi", "m107", "m249", "rpg", "rgd", "smoke",
                "m1911", "elcan", "flash", "shell", "electronics", "vise",
                "anpeq", "scope"
            };

            var allRenderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude);
            foreach (var mr in allRenderers)
            {
                if (mr == null || !mr.enabled || !mr.gameObject.activeInHierarchy) continue;

                var go = mr.gameObject;
                string lowerName = go.name.ToLower();

                // Comprobar si coincide con palabras clave de props o armas
                bool isProp = false;
                for (int k = 0; k < propKeywords.Length; k++)
                {
                    if (lowerName.Contains(propKeywords[k]))
                    {
                        isProp = true;
                        break;
                    }
                }

                if (!isProp) continue;

                // Habilitar collider existente si lo hay
                var existingCols = go.GetComponentsInChildren<Collider>(true);
                if (existingCols.Length > 0)
                {
                    foreach (var c in existingCols) c.enabled = true;
                    continue;
                }

                var parent = go.transform.parent;
                if (parent != null && parent.GetComponent<Collider>() != null && !parent.name.StartsWith("---"))
                {
                    parent.GetComponent<Collider>().enabled = true;
                    continue;
                }

                // Añadir BoxCollider envolvente seguro para solidez física
                var mf = go.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    var bc = go.AddComponent<BoxCollider>();
                    Bounds b = mf.sharedMesh.bounds;
                    bc.center = b.center;
                    bc.size = new Vector3(
                        Mathf.Max(0.05f, b.size.x),
                        Mathf.Max(0.05f, b.size.y),
                        Mathf.Max(0.05f, b.size.z)
                    );
                }
                else
                {
                    var bc = go.AddComponent<BoxCollider>();
                    Vector3 localCenter = go.transform.InverseTransformPoint(mr.bounds.center);
                    Vector3 localSize = go.transform.InverseTransformVector(mr.bounds.size);
                    bc.center = localCenter;
                    bc.size = new Vector3(
                        Mathf.Max(0.05f, Mathf.Abs(localSize.x)),
                        Mathf.Max(0.05f, Mathf.Abs(localSize.y)),
                        Mathf.Max(0.05f, Mathf.Abs(localSize.z))
                    );
                }
            }
        }

        private static void EnforceScreensAlignment()
        {
            // Dejar la pantalla montada limpiamente en la pared de la derecha orientada hacia la galería (de frente al tirador)
            var scoreboard = GameObject.Find("Scoreboard_HUD");
            if (scoreboard != null)
            {
                scoreboard.transform.position = new Vector3(7.46f, 1.85f, 4.5f);
                scoreboard.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            }
        }

        /// <summary>
        /// Garantiza que las paredes, suelo y techo de la sala tengan colliders sólidos.
        /// Los objetos creados con CreatePrimitive ya tienen BoxCollider, pero este método
        /// actúa como red de seguridad por si algún collider fue eliminado accidentalmente.
        /// También añade el VRBoundaryEnforcer al rig del jugador si no lo tiene.
        /// </summary>
        private static void EnforceRoomStructureColliders()
        {
            string[] structureNames = {
                // Escena 1: MainMenu
                "Floor", "Ceiling",
                "Back_Wall", "Left_Wall", "Right_Wall", "Rear_Wall",
                "Rear_Armory_Door", "Door_Frame",
                "Back_Storage_Counter", "Wall_Pegboard",
                "Rear_Wall_Pegboard_Left", "Rear_Wall_Pegboard_Right",
                "Left_Wall_Pegboard", "Right_Wall_Pegboard",
                "Right_Wall_Shelf",
                // Escena 2: WeaponAssembly (Taller)
                "Front_Wall", "Armory_Security_Door",
                "Wall_Gun_Pegboard", "Wall_Gun_Pegboard_Left",
                "Divider_Rear_Wall", "Divider_Window_Base",
                "Divider_Ballistic_Glass", "Window_Header_Wall",
                "Window_Frame_Top", "Window_Frame_Bottom",
                "Window_Frame_Left", "Window_Frame_Right",
                "Door_Post_Left", "Door_Post_Right", "Door_Lintel_Top",
                "Door_Header_Wall", "Door_Sign_Backplate",
                // Escena 2: WeaponAssembly (Polígono de Tiro)
                "Range_Floor", "Range_Ceiling",
                "Range_Right_Wall", "Range_Rear_Wall",
                "Range_Bullet_Trap_Wall", "Range_Downrange_Left_Wall"
            };

            foreach (var name in structureNames)
            {
                var go = GameObject.Find(name);
                if (go == null) continue;

                // Asegurar que tiene al menos un Collider activo
                var col = go.GetComponent<Collider>();
                if (col == null)
                {
                    // Añadir BoxCollider (coincide con la forma del cubo primitivo)
                    go.AddComponent<BoxCollider>();
                }
                else if (!col.enabled)
                {
                    col.enabled = true;
                }
            }

            // Añadir VRBoundaryEnforcer al rig del jugador de cualquiera de las dos escenas
            var rig = GameObject.Find("XR_Assembly_PlayerRig") ?? GameObject.Find("XR_Origin_Rig");
            if (rig != null && rig.GetComponent<VRBoundaryEnforcer>() == null)
            {
                rig.AddComponent<VRBoundaryEnforcer>();
            }
        }

        /// <summary>
        /// Elimina o desactiva colisionadores invisibles en la zona de spawn y tránsito del jugador
        /// que puedan bloquear el movimiento sin ser visibles.
        /// Limpia la zona caminable sin tocar decoraciones ni elementos de juego.
        /// </summary>
        private static void ClearSpawnArea()
        {
            // 1. Asegurar que el propio rig del jugador no contenga colisionadores en mandos o geometrías
            // visuales que puedan colisionar con su propio CharacterController y trabar el movimiento
            var rig = GameObject.Find("XR_Assembly_PlayerRig") ?? GameObject.Find("XR_Origin_Rig");
            if (rig != null)
            {
                var rigColliders = rig.GetComponentsInChildren<Collider>();
                foreach (var c in rigColliders)
                {
                    if (c.gameObject != rig && !(c is CharacterController))
                    {
                        c.enabled = false;
                    }
                }
            }

            // 2. Zona de tránsito del jugador
            Vector3 spawnPos = Vector3.zero;

            // Nombres de objetos estructurales, mesas, piezas o UI que no deben ser tocados
            string[] protectedNames = {
                "Floor", "Ceiling", "Back_Wall", "Left_Wall", "Right_Wall", "Rear_Wall",
                "Rear_Armory_Door", "Door_Frame", "Workbench_Frontal",
                "Back_Storage_Counter", "Right_Wall_Shelf",
                "Front_Wall", "Divider_Rear_Wall", "Armory_Security_Door",
                "Range_Floor", "Range_Ceiling", "Range_Right_Wall", "Range_Rear_Wall",
                "Range_Bullet_Trap_Wall", "Range_Entry_Trigger",
                "Central_Assembly_Workbench", "Armorer_Disassembly_Mat",
                "XR_Origin_Rig", "XR_Assembly_PlayerRig", "Main Camera",
                "LeftHand_Controller", "RightHand_Controller",
                "LeftHand_OculusTouch", "RightHand_OculusTouch",
                "VR_MainMenu_Canvas", "VR_ControllerGuide_HUD",
                "Anatomy_Inspection_Station", "Holographic_Assembly_HUD",
                "Holographic_Reference_Gun", "--- DISASSEMBLED PIECES (ON TABLE) ---",
                "EventSystem"
            };

            var allColliders = Object.FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var col in allColliders)
            {
                if (col == null || !col.enabled) continue;
                if (col is CharacterController) continue;
                if (col.isTrigger) continue; // Nunca desactivar triggers de entrada o interacción

                var go = col.gameObject;

                // No tocar objetos protegidos
                bool isProtected = false;
                foreach (var pName in protectedNames)
                {
                    if (go.name == pName || go.transform.root.name == pName)
                    {
                        isProtected = true;
                        break;
                    }
                }
                if (isProtected) continue;

                // No tocar partes directas del banco de trabajo o muebles
                if (go.transform.parent != null &&
                    (go.transform.parent.name == "Workbench_Frontal" ||
                     go.transform.parent.name == "Back_Storage_Counter" ||
                     go.transform.parent.name == "Central_Assembly_Workbench"))
                {
                    continue;
                }

                // Verificar si el objeto o sus hijos tienen un Renderer visual activo
                var renderers = go.GetComponentsInChildren<Renderer>();
                var parentRenderer = go.GetComponentInParent<Renderer>();
                bool hasVisual = (parentRenderer != null && parentRenderer.enabled) ||
                                 (renderers != null && renderers.Length > 0 && System.Array.Exists(renderers, r => r.enabled));

                // Si tiene visual (arma, caja, prop decorativo), DEBE SER SÓLIDO (no tocarlo)
                if (hasVisual) continue;

                // Comprobar si este colisionador invisible está dentro del área caminable inmediata
                Vector3 objPos = col.bounds.center;
                float distX = Mathf.Abs(objPos.x - spawnPos.x);
                float distZ = objPos.z - spawnPos.z;

                // Área caminable entre la mesa frontal y la parte trasera: X [-2.2, 2.2], Z [-4.0, 0.85]
                if (distX < 2.2f && distZ >= -4.0f && distZ <= 0.85f && objPos.y < 2.0f)
                {
                    col.enabled = false;
                }
            }
        }
    }
}
