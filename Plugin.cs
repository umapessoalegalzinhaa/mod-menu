using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using GorillaLibrary;
using UnityEngine;
using UnityEngine.XR;

namespace MonkeFlightMod
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInDependency("dev.gorillalibrary", BepInDependency.DependencyFlags.HardDependency)]
    public sealed class Plugin : GorillaUnityPlugin
    {
        private const string PluginGuid = "com.example.monkeflight";
        private const string PluginName = "Monke Flight + Platforms";
        private const string PluginVersion = "1.4.0";
        private const float TriggerThreshold = 0.65f;
        private const float FlightSpeed = 7.5f;
        private const float PcFlightSpeed = 9.0f;
        private const float WasdSpeed = 6.5f;
        private const float SpeedBoostMultiplier = 1.6f;
        private const float CameraLookSensitivity = 0.22f;
        private const float KeyTurnSpeed = 120f;
        private const int MaxPlatforms = 16;
        private const float PlatformLifetime = 12f;

        private bool menuOpen;
        private bool privateRoomConfirmed;
        private bool flyEnabled;
        private bool pcFlyEnabled;
        private bool noClipEnabled;
        private bool platformsEnabled;
        private bool wasdEnabled;
        private bool speedBoostEnabled;
        private bool flightActive;
        private bool pcFlightActive;
        private bool previousA;
        private bool previousPcFlyKey;
        private bool previousLeftTrigger;
        private bool previousRightTrigger;
        private bool gravityCaptured;
        private bool originalUseGravity;
        private bool loggedFirstUpdate;
        private bool loggedFirstGui;
        private bool loggedPlayerFound;
        private bool loggedHandsFound;
        private bool menuClickConsumedThisFrame;

        private float camYaw;
        private float camPitch;
        private bool cameraAnglesInitialized;

        private Rigidbody playerBody;
        private Transform playerRoot;
        private float nextPlayerLookup;
        private float nextHandLookup;
        private Transform leftHand;
        private Transform rightHand;
        private readonly Queue<GameObject> platforms = new Queue<GameObject>();
        private readonly Dictionary<string, MemberInfo> memberCache = new Dictionary<string, MemberInfo>();
        private readonly List<Collider> disabledColliders = new List<Collider>();

        private Rect windowRect = new Rect(30f, 30f, 500f, 650f);

        private bool inputSystemChecked;
        private PropertyInfo keyboardCurrentProp;
        private PropertyInfo mouseCurrentProp;
        private PropertyInfo f3KeyProp;
        private PropertyInfo fKeyProp;
        private PropertyInfo wKeyProp;
        private PropertyInfo aKeyProp;
        private PropertyInfo sKeyProp;
        private PropertyInfo dKeyProp;
        private PropertyInfo qKeyProp;
        private PropertyInfo eKeyProp;
        private PropertyInfo spaceKeyProp;
        private PropertyInfo leftCtrlKeyProp;
        private PropertyInfo leftButtonProp;
        private PropertyInfo rightButtonProp;
        private PropertyInfo positionProp;
        private PropertyInfo deltaProp;
        private PropertyInfo wasPressedThisFrameProp;
        private PropertyInfo isPressedProp;
        private MethodInfo readVector2Method;

        private void Awake()
        {
            Logger.LogInfo("[MonkeFlightMod] Awake() iniciado - Plugin carregado pelo BepInEx 5.");
            Logger.LogInfo("[MonkeFlightMod] Dependencia dev.gorillalibrary declarada; Utilla nao e utilizado.");
            Logger.LogInfo("[MonkeFlightMod] Pressione F3 para abrir/fechar o menu.");
        }

        private void Start()
        {
            Logger.LogInfo("[MonkeFlightMod] Start() concluido.");
        }

        private void Update()
        {
            if (!loggedFirstUpdate)
            {
                loggedFirstUpdate = true;
                Logger.LogInfo("[MonkeFlightMod] Primeiro Update() executado com sucesso.");
            }

            menuClickConsumedThisFrame = false;

            try
            {
                if (IsF3PressedThisFrame())
                {
                    menuOpen = !menuOpen;
                    Logger.LogInfo("[MonkeFlightMod] Tecla F3 detectada! menuOpen agora = " + menuOpen);
                }

                if (menuOpen)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;

                    if (IsLeftMousePressedThisFrame() && !menuClickConsumedThisFrame)
                    {
                        Vector2 mousePos = GetGuiMousePosition();
                        HandleMenuClickOnce(mousePos);
                    }
                }

                if (!privateRoomConfirmed)
                {
                    ResetGameplayState();
                    return;
                }

                UpdateNoClipState();
                UpdateHandCache();
                InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

                bool leftTrigger = ReadTrigger(left, leftHand);
                bool rightTrigger = ReadTrigger(right, rightHand);

                if (platformsEnabled)
                {
                    if (leftTrigger && !previousLeftTrigger) CreatePlatform(leftHand, left, XRNode.LeftHand, "Left");
                    if (rightTrigger && !previousRightTrigger) CreatePlatform(rightHand, right, XRNode.RightHand, "Right");
                }
                previousLeftTrigger = leftTrigger;
                previousRightTrigger = rightTrigger;

                bool aPressed = ReadPrimaryButton(right);
                if (flyEnabled && aPressed && !previousA)
                {
                    flightActive = !flightActive;
                    Logger.LogInfo("[MonkeFlightMod] Botao A (controle direito) pressionado. flightActive = " + flightActive);
                }
                previousA = aPressed;

                bool fPressed = IsKeyPressed(fKeyProp);
                if (pcFlyEnabled && fPressed && !previousPcFlyKey)
                {
                    pcFlightActive = !pcFlightActive;
                    cameraAnglesInitialized = false;
                    Logger.LogInfo("[MonkeFlightMod] Tecla F pressionada. pcFlightActive = " + pcFlightActive);
                }
                previousPcFlyKey = fPressed;

                if (flightActive && flyEnabled)
                    ApplyFlight(left, right);
                else if (pcFlightActive && pcFlyEnabled)
                    ApplyPcFlight();
                else if (!noClipEnabled)
                    RestoreGravity();

                if (wasdEnabled && !(pcFlightActive && pcFlyEnabled))
                    ApplyWasdAndCamera();

                if (speedBoostEnabled && !flightActive && !(pcFlightActive && pcFlyEnabled))
                    ApplySpeedBoost(left);
            }
            catch (Exception ex)
            {
                Logger.LogError("[MonkeFlightMod] Erro durante Update(): " + ex);
            }
        }

        private void HandleMenuClickOnce(Vector2 guiPos)
        {
            if (!windowRect.Contains(guiPos)) return;

            menuClickConsumedThisFrame = true;
            float localY = guiPos.y - windowRect.y;
            Logger.LogInfo("[MonkeFlightMod] Clique unico processado em localY=" + localY.ToString("F0"));

            if (localY >= 100f && localY <= 136f)
            {
                privateRoomConfirmed = !privateRoomConfirmed;
                Logger.LogInfo("[MonkeFlightMod] Toggle sala privada: " + privateRoomConfirmed);
                return;
            }

            if (!privateRoomConfirmed) return;

            if (localY >= 145f && localY <= 188f)
            {
                flyEnabled = !flyEnabled;
                if (!flyEnabled) StopFlight();
                Logger.LogInfo("[MonkeFlightMod] Fly: " + flyEnabled);
            }
            else if (localY >= 192f && localY <= 235f)
            {
                pcFlyEnabled = !pcFlyEnabled;
                if (!pcFlyEnabled) StopPcFlight();
                Logger.LogInfo("[MonkeFlightMod] Fly PC: " + pcFlyEnabled);
            }
            else if (localY >= 239f && localY <= 282f)
            {
                noClipEnabled = !noClipEnabled;
                UpdateNoClipState();
                Logger.LogInfo("[MonkeFlightMod] No Clip: " + noClipEnabled);
            }
            else if (localY >= 286f && localY <= 329f)
            {
                platformsEnabled = !platformsEnabled;
                if (!platformsEnabled) ClearPlatforms();
                Logger.LogInfo("[MonkeFlightMod] Plataformas: " + platformsEnabled);
            }
            else if (localY >= 333f && localY <= 376f)
            {
                wasdEnabled = !wasdEnabled;
                cameraAnglesInitialized = false;
                Logger.LogInfo("[MonkeFlightMod] WASD: " + wasdEnabled);
            }
            else if (localY >= 380f && localY <= 423f)
            {
                DisconnectLobby();
            }
            else if (localY >= 427f && localY <= 470f)
            {
                speedBoostEnabled = !speedBoostEnabled;
                Logger.LogInfo("[MonkeFlightMod] Speed Boost: " + speedBoostEnabled);
            }
        }

        private void UpdateNoClipState()
        {
            Transform root = GetPlayerRoot();
            Rigidbody body = GetPlayerBody();

            if (noClipEnabled)
            {
                if (body != null)
                {
                    if (!gravityCaptured)
                    {
                        originalUseGravity = body.useGravity;
                        gravityCaptured = true;
                    }
                    body.useGravity = false;
                    body.velocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }

                Transform target = root != null ? root : (body != null ? body.transform : null);
                if (target != null && disabledColliders.Count == 0)
                {
                    Collider[] cols = target.GetComponentsInChildren<Collider>(true);
                    for (int i = 0; i < cols.Length; i++)
                    {
                        if (cols[i] != null && cols[i].enabled)
                        {
                            cols[i].enabled = false;
                            disabledColliders.Add(cols[i]);
                        }
                    }
                }
            }
            else
            {
                RestoreColliders();
                if (!flightActive && !pcFlightActive)
                {
                    RestoreGravity();
                }
            }
        }

        private void RestoreColliders()
        {
            for (int i = 0; i < disabledColliders.Count; i++)
            {
                if (disabledColliders[i] != null)
                {
                    disabledColliders[i].enabled = true;
                }
            }
            disabledColliders.Clear();
        }

        private void DisconnectLobby()
        {
            Logger.LogInfo("[MonkeFlightMod] Tentando desconectar do lobby...");
            try
            {
                Type photonNetworkType = FindType("Photon.Pun.PhotonNetwork");
                if (photonNetworkType == null)
                {
                    photonNetworkType = FindType("PhotonNetwork");
                }

                if (photonNetworkType != null)
                {
                    MethodInfo disconnectMethod = photonNetworkType.GetMethod("Disconnect", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (disconnectMethod != null)
                    {
                        disconnectMethod.Invoke(null, null);
                        Logger.LogInfo("[MonkeFlightMod] PhotonNetwork.Disconnect() invocado com sucesso.");
                        return;
                    }
                }

                Logger.LogWarning("[MonkeFlightMod] Nao foi possivel encontrar PhotonNetwork.Disconnect().");
            }
            catch (Exception ex)
            {
                Logger.LogError("[MonkeFlightMod] Erro ao desconectar do lobby: " + ex.Message);
            }
        }

        private void InitInputSystem()
        {
            if (inputSystemChecked) return;
            inputSystemChecked = true;

            try
            {
                Type keyboardType = FindType("UnityEngine.InputSystem.Keyboard");
                if (keyboardType != null)
                {
                    keyboardCurrentProp = keyboardType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                    f3KeyProp = keyboardType.GetProperty("f3Key", BindingFlags.Public | BindingFlags.Instance);
                    fKeyProp = keyboardType.GetProperty("fKey", BindingFlags.Public | BindingFlags.Instance);
                    wKeyProp = keyboardType.GetProperty("wKey", BindingFlags.Public | BindingFlags.Instance);
                    aKeyProp = keyboardType.GetProperty("aKey", BindingFlags.Public | BindingFlags.Instance);
                    sKeyProp = keyboardType.GetProperty("sKey", BindingFlags.Public | BindingFlags.Instance);
                    dKeyProp = keyboardType.GetProperty("dKey", BindingFlags.Public | BindingFlags.Instance);
                    qKeyProp = keyboardType.GetProperty("qKey", BindingFlags.Public | BindingFlags.Instance);
                    eKeyProp = keyboardType.GetProperty("eKey", BindingFlags.Public | BindingFlags.Instance);
                    spaceKeyProp = keyboardType.GetProperty("spaceKey", BindingFlags.Public | BindingFlags.Instance);
                    leftCtrlKeyProp = keyboardType.GetProperty("leftCtrlKey", BindingFlags.Public | BindingFlags.Instance);
                }

                Type mouseType = FindType("UnityEngine.InputSystem.Mouse");
                if (mouseType != null)
                {
                    mouseCurrentProp = mouseType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                    leftButtonProp = mouseType.GetProperty("leftButton", BindingFlags.Public | BindingFlags.Instance);
                    rightButtonProp = mouseType.GetProperty("rightButton", BindingFlags.Public | BindingFlags.Instance);
                    positionProp = mouseType.GetProperty("position", BindingFlags.Public | BindingFlags.Instance);
                    deltaProp = mouseType.GetProperty("delta", BindingFlags.Public | BindingFlags.Instance);
                }

                Logger.LogInfo("[MonkeFlightMod] Input System (Keyboard + Mouse) inicializado. kb=" + (keyboardType != null) + ", mouse=" + (mouseType != null));
            }
            catch (Exception ex)
            {
                Logger.LogError("[MonkeFlightMod] Erro ao inicializar Input System: " + ex.Message);
            }
        }

        private object GetCurrentKeyboard()
        {
            InitInputSystem();
            if (keyboardCurrentProp == null) return null;
            return keyboardCurrentProp.GetValue(null, null);
        }

        private object GetCurrentMouse()
        {
            InitInputSystem();
            if (mouseCurrentProp == null) return null;
            return mouseCurrentProp.GetValue(null, null);
        }

        private bool IsF3PressedThisFrame()
        {
            object keyboard = GetCurrentKeyboard();
            if (keyboard == null || f3KeyProp == null) return false;

            object f3Key = f3KeyProp.GetValue(keyboard, null);
            if (f3Key == null) return false;

            if (wasPressedThisFrameProp == null)
            {
                wasPressedThisFrameProp = f3Key.GetType().GetProperty("wasPressedThisFrame", BindingFlags.Public | BindingFlags.Instance);
            }

            if (wasPressedThisFrameProp == null) return false;
            return (bool)wasPressedThisFrameProp.GetValue(f3Key, null);
        }

        private bool IsLeftMousePressedThisFrame()
        {
            object mouse = GetCurrentMouse();
            if (mouse == null || leftButtonProp == null) return false;

            object btn = leftButtonProp.GetValue(mouse, null);
            if (btn == null) return false;

            if (wasPressedThisFrameProp == null)
            {
                wasPressedThisFrameProp = btn.GetType().GetProperty("wasPressedThisFrame", BindingFlags.Public | BindingFlags.Instance);
            }

            if (wasPressedThisFrameProp == null) return false;
            return (bool)wasPressedThisFrameProp.GetValue(btn, null);
        }

        private Vector2 GetGuiMousePosition()
        {
            object mouse = GetCurrentMouse();
            if (mouse != null && positionProp != null)
            {
                object posControl = positionProp.GetValue(mouse, null);
                if (posControl != null)
                {
                    if (readVector2Method == null)
                    {
                        readVector2Method = posControl.GetType().GetMethod("ReadValue", BindingFlags.Public | BindingFlags.Instance);
                    }
                    if (readVector2Method != null)
                    {
                        object val = readVector2Method.Invoke(posControl, null);
                        if (val is Vector2)
                        {
                            Vector2 v = (Vector2)val;
                            return new Vector2(v.x, Screen.height - v.y);
                        }
                    }
                }
            }
            return Vector2.zero;
        }

        private bool IsKeyPressed(PropertyInfo keyProp)
        {
            object keyboard = GetCurrentKeyboard();
            if (keyboard == null || keyProp == null) return false;

            object keyControl = keyProp.GetValue(keyboard, null);
            if (keyControl == null) return false;

            if (isPressedProp == null)
            {
                isPressedProp = keyControl.GetType().GetProperty("isPressed", BindingFlags.Public | BindingFlags.Instance);
            }

            if (isPressedProp == null) return false;
            return (bool)isPressedProp.GetValue(keyControl, null);
        }

        private bool IsRightMousePressed()
        {
            object mouse = GetCurrentMouse();
            if (mouse == null || rightButtonProp == null) return false;

            object btn = rightButtonProp.GetValue(mouse, null);
            if (btn == null) return false;

            if (isPressedProp == null)
            {
                isPressedProp = btn.GetType().GetProperty("isPressed", BindingFlags.Public | BindingFlags.Instance);
            }

            if (isPressedProp == null) return false;
            return (bool)isPressedProp.GetValue(btn, null);
        }

        private Vector2 ReadMouseDelta()
        {
            object mouse = GetCurrentMouse();
            if (mouse == null || deltaProp == null) return Vector2.zero;

            object deltaControl = deltaProp.GetValue(mouse, null);
            if (deltaControl == null) return Vector2.zero;

            if (readVector2Method == null)
            {
                readVector2Method = deltaControl.GetType().GetMethod("ReadValue", BindingFlags.Public | BindingFlags.Instance);
            }

            if (readVector2Method == null) return Vector2.zero;
            object val = readVector2Method.Invoke(deltaControl, null);
            return val is Vector2 ? (Vector2)val : Vector2.zero;
        }

        private void OnGUI()
        {
            if (!menuOpen) return;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (!loggedFirstGui)
            {
                loggedFirstGui = true;
                Logger.LogInfo("[MonkeFlightMod] OnGUI() desenhando janela do menu.");
            }

            try
            {
                GUIStyle windowStyle = new GUIStyle(GUI.skin.window);
                windowStyle.fontSize = 18;
                windowStyle.padding = new RectOffset(14, 14, 34, 14);

                windowRect = GUI.Window(741203, windowRect, DrawMenu, "MONKE FLIGHT + PLATFORMS", windowStyle);
            }
            catch (Exception ex)
            {
                Logger.LogError("[MonkeFlightMod] Erro durante OnGUI(): " + ex);
            }
        }

        private void DrawMenu(int id)
        {
            GUIStyle labelStyle = new GUIStyle(GUI.skin.label);
            labelStyle.fontSize = 16;
            labelStyle.wordWrap = true;

            GUIStyle toggleStyle = new GUIStyle(GUI.skin.toggle);
            toggleStyle.fontSize = 16;
            toggleStyle.wordWrap = true;

            GUIStyle buttonStyle = new GUIStyle(GUI.skin.button);
            buttonStyle.fontSize = 17;
            buttonStyle.fixedHeight = 42f;

            GUILayout.BeginVertical();
            GUILayout.Label("F3: mostrar / ocultar menu", labelStyle);
            GUILayout.Space(6f);
            GUILayout.Label("AVISO: use apenas em sala privada com mods.", labelStyle);
            GUILayout.Space(4f);

            bool newConfirmed = GUILayout.Toggle(privateRoomConfirmed, " Confirmo que estou em sala privada com mods", toggleStyle);
            if (newConfirmed != privateRoomConfirmed && !menuClickConsumedThisFrame)
            {
                privateRoomConfirmed = newConfirmed;
                menuClickConsumedThisFrame = true;
                Logger.LogInfo("[MonkeFlightMod] Confirmacao de sala privada: " + privateRoomConfirmed);
            }
            GUILayout.Space(10f);

            GUI.enabled = privateRoomConfirmed;
            if (GUILayout.Button("Fly (Botao A): " + (flyEnabled ? "ON" : "OFF"), buttonStyle) && !menuClickConsumedThisFrame)
            {
                flyEnabled = !flyEnabled;
                if (!flyEnabled) StopFlight();
                menuClickConsumedThisFrame = true;
                Logger.LogInfo("[MonkeFlightMod] Fly toggled: " + flyEnabled);
            }
            GUILayout.Space(4f);
            if (GUILayout.Button("Fly PC (F / WASD): " + (pcFlyEnabled ? "ON" : "OFF"), buttonStyle) && !menuClickConsumedThisFrame)
            {
                pcFlyEnabled = !pcFlyEnabled;
                if (!pcFlyEnabled) StopPcFlight();
                menuClickConsumedThisFrame = true;
                Logger.LogInfo("[MonkeFlightMod] Fly PC toggled: " + pcFlyEnabled);
            }
            GUILayout.Space(4f);
            if (GUILayout.Button("No Clip: " + (noClipEnabled ? "ON" : "OFF"), buttonStyle) && !menuClickConsumedThisFrame)
            {
                noClipEnabled = !noClipEnabled;
                UpdateNoClipState();
                menuClickConsumedThisFrame = true;
                Logger.LogInfo("[MonkeFlightMod] No Clip toggled: " + noClipEnabled);
            }
            GUILayout.Space(4f);
            if (GUILayout.Button("Plataformas (Trigger): " + (platformsEnabled ? "ON" : "OFF"), buttonStyle) && !menuClickConsumedThisFrame)
            {
                platformsEnabled = !platformsEnabled;
                if (!platformsEnabled) ClearPlatforms();
                menuClickConsumedThisFrame = true;
                Logger.LogInfo("[MonkeFlightMod] Plataformas toggled: " + platformsEnabled);
            }
            GUILayout.Space(4f);
            if (GUILayout.Button("WASD + Camera: " + (wasdEnabled ? "ON" : "OFF"), buttonStyle) && !menuClickConsumedThisFrame)
            {
                wasdEnabled = !wasdEnabled;
                cameraAnglesInitialized = false;
                menuClickConsumedThisFrame = true;
                Logger.LogInfo("[MonkeFlightMod] WASD toggled: " + wasdEnabled);
            }
            GUILayout.Space(4f);
            if (GUILayout.Button("Disconnect Lobby", buttonStyle) && !menuClickConsumedThisFrame)
            {
                menuClickConsumedThisFrame = true;
                DisconnectLobby();
            }
            GUILayout.Space(4f);
            if (GUILayout.Button("Speed Boost: " + (speedBoostEnabled ? "ON" : "OFF"), buttonStyle) && !menuClickConsumedThisFrame)
            {
                speedBoostEnabled = !speedBoostEnabled;
                menuClickConsumedThisFrame = true;
                Logger.LogInfo("[MonkeFlightMod] Speed Boost toggled: " + speedBoostEnabled);
            }
            GUI.enabled = true;

            GUILayout.Space(10f);
            GUILayout.Label("Fly PC: F alterna voo | W/A/S/D + Space/Ctrl.", labelStyle);
            GUILayout.Label("No Clip: atravessa colisoes enquanto ON.", labelStyle);
            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void ApplyPcFlight()
        {
            Transform root = GetPlayerRoot();
            Rigidbody body = GetPlayerBody();
            Camera mainCam = Camera.main;
            Transform view = mainCam != null ? mainCam.transform : root;
            if (root == null && body == null && view == null) return;

            if (body != null)
            {
                if (!gravityCaptured)
                {
                    originalUseGravity = body.useGravity;
                    gravityCaptured = true;
                }
                body.useGravity = false;
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }

            if (!cameraAnglesInitialized && view != null)
            {
                Vector3 euler = view.eulerAngles;
                camYaw = euler.y;
                camPitch = euler.x;
                if (camPitch > 180f) camPitch -= 360f;
                cameraAnglesInitialized = true;
            }

            float turnInput = 0f;
            if (IsKeyPressed(qKeyProp)) turnInput -= 1f;
            if (IsKeyPressed(eKeyProp)) turnInput += 1f;
            if (Mathf.Abs(turnInput) > 0.01f)
            {
                camYaw += turnInput * KeyTurnSpeed * Time.deltaTime;
            }

            if (IsRightMousePressed())
            {
                Vector2 deltaMouse = ReadMouseDelta();
                camYaw += deltaMouse.x * CameraLookSensitivity;
                camPitch -= deltaMouse.y * CameraLookSensitivity;
                camPitch = Mathf.Clamp(camPitch, -85f, 85f);
            }

            if (view != null)
            {
                view.rotation = Quaternion.Euler(camPitch, camYaw, 0f);
            }

            Vector3 forward = view != null ? view.forward : Vector3.forward;
            Vector3 right = view != null ? view.right : Vector3.right;
            forward.y = 0f;
            right.y = 0f;
            if (forward.sqrMagnitude > 0.001f) forward.Normalize();
            if (right.sqrMagnitude > 0.001f) right.Normalize();

            float x = 0f;
            float z = 0f;
            float y = 0f;
            if (IsKeyPressed(aKeyProp)) x -= 1f;
            if (IsKeyPressed(dKeyProp)) x += 1f;
            if (IsKeyPressed(wKeyProp)) z += 1f;
            if (IsKeyPressed(sKeyProp)) z -= 1f;
            if (IsKeyPressed(spaceKeyProp)) y += 1f;
            if (IsKeyPressed(leftCtrlKeyProp)) y -= 1f;

            Vector3 direction = right * x + forward * z + Vector3.up * y;
            if (direction.sqrMagnitude > 0.001f)
            {
                direction.Normalize();
                float speed = PcFlightSpeed * (speedBoostEnabled ? SpeedBoostMultiplier : 1f);
                Vector3 delta = direction * (speed * Time.deltaTime);

                if (root != null)
                {
                    root.position += delta;
                }
                if (body != null)
                {
                    body.position += delta;
                    body.velocity = Vector3.zero;
                }
            }
        }

        private void ApplySpeedBoost(InputDevice left)
        {
            Transform root = GetPlayerRoot();
            Rigidbody body = GetPlayerBody();
            if (root == null && body == null) return;

            Transform view = Camera.main != null ? Camera.main.transform : root;
            Vector3 forward = view != null ? view.forward : Vector3.forward;
            Vector3 right = view != null ? view.right : Vector3.right;
            forward.y = 0f;
            right.y = 0f;
            if (forward.sqrMagnitude > 0.001f) forward.Normalize();
            if (right.sqrMagnitude > 0.001f) right.Normalize();

            Vector2 leftAxis = ReadAxis(left);
            float moveX = leftAxis.x;
            float moveZ = leftAxis.y;

            if (Mathf.Abs(moveX) < 0.05f && Mathf.Abs(moveZ) < 0.05f)
            {
                if (IsKeyPressed(aKeyProp)) moveX -= 1f;
                if (IsKeyPressed(dKeyProp)) moveX += 1f;
                if (IsKeyPressed(wKeyProp)) moveZ += 1f;
                if (IsKeyPressed(sKeyProp)) moveZ -= 1f;
            }

            Vector3 dir = right * moveX + forward * moveZ;
            if (dir.sqrMagnitude <= 0.001f) return;

            dir = Vector3.ClampMagnitude(dir, 1f);
            float extraSpeed = WasdSpeed * (SpeedBoostMultiplier - 1f);
            Vector3 boostDelta = dir * (extraSpeed * Time.deltaTime);

            if (root != null)
            {
                root.position += boostDelta;
            }
            else if (body != null)
            {
                body.transform.position += boostDelta;
            }

            if (body != null)
            {
                Vector3 vel = body.velocity;
                Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
                if (horiz.sqrMagnitude > 0.01f)
                {
                    Vector3 boostedHoriz = horiz * SpeedBoostMultiplier;
                    body.velocity = new Vector3(boostedHoriz.x, vel.y, boostedHoriz.z);
                }
            }
        }

        private void ApplyFlight(InputDevice left, InputDevice right)
        {
            Transform root = GetPlayerRoot();
            Rigidbody body = GetPlayerBody();
            if (root == null && body == null) return;

            if (body != null)
            {
                if (!gravityCaptured)
                {
                    originalUseGravity = body.useGravity;
                    gravityCaptured = true;
                }
                body.useGravity = false;
            }

            Vector2 leftAxis = ReadAxis(left);
            Vector2 rightAxis = ReadAxis(right);
            Transform cameraTransform = Camera.main != null ? Camera.main.transform : root;
            Vector3 forward = cameraTransform != null ? cameraTransform.forward : Vector3.forward;
            Vector3 rightVector = cameraTransform != null ? cameraTransform.right : Vector3.right;
            forward.y = 0f;
            rightVector.y = 0f;
            if (forward.sqrMagnitude > 0.001f) forward.Normalize();
            if (rightVector.sqrMagnitude > 0.001f) rightVector.Normalize();

            float speed = FlightSpeed * (speedBoostEnabled ? SpeedBoostMultiplier : 1f);
            Vector3 moveDir = forward * leftAxis.y + rightVector * leftAxis.x + Vector3.up * rightAxis.y;
            if (moveDir.sqrMagnitude > 0.001f)
            {
                Vector3 clamped = Vector3.ClampMagnitude(moveDir, 1f);
                if (root != null)
                {
                    root.position += clamped * (speed * Time.deltaTime);
                }
                if (body != null)
                {
                    body.velocity = clamped * speed;
                }
            }
            else if (body != null)
            {
                body.velocity = Vector3.zero;
            }
        }

        private void ApplyWasdAndCamera()
        {
            Transform root = GetPlayerRoot();
            Rigidbody body = GetPlayerBody();
            Camera mainCam = Camera.main;
            Transform view = mainCam != null ? mainCam.transform : root;
            if (root == null && body == null && view == null) return;

            if (!cameraAnglesInitialized && view != null)
            {
                Vector3 euler = view.eulerAngles;
                camYaw = euler.y;
                camPitch = euler.x;
                if (camPitch > 180f) camPitch -= 360f;
                cameraAnglesInitialized = true;
            }

            float turnInput = 0f;
            if (IsKeyPressed(qKeyProp)) turnInput -= 1f;
            if (IsKeyPressed(eKeyProp)) turnInput += 1f;

            if (Mathf.Abs(turnInput) > 0.01f)
            {
                camYaw += turnInput * KeyTurnSpeed * Time.deltaTime;
            }

            if (IsRightMousePressed())
            {
                Vector2 deltaMouse = ReadMouseDelta();
                camYaw += deltaMouse.x * CameraLookSensitivity;
                camPitch -= deltaMouse.y * CameraLookSensitivity;
                camPitch = Mathf.Clamp(camPitch, -85f, 85f);
            }

            if (view != null)
            {
                view.rotation = Quaternion.Euler(camPitch, camYaw, 0f);
            }

            Vector3 forward = view != null ? view.forward : Vector3.forward;
            Vector3 right = view != null ? view.right : Vector3.right;
            forward.y = 0f;
            right.y = 0f;
            if (forward.sqrMagnitude > 0.001f) forward.Normalize();
            if (right.sqrMagnitude > 0.001f) right.Normalize();

            float x = 0f;
            float z = 0f;
            float y = 0f;
            if (IsKeyPressed(aKeyProp)) x -= 1f;
            if (IsKeyPressed(dKeyProp)) x += 1f;
            if (IsKeyPressed(wKeyProp)) z += 1f;
            if (IsKeyPressed(sKeyProp)) z -= 1f;
            if (IsKeyPressed(spaceKeyProp)) y += 1f;
            if (IsKeyPressed(leftCtrlKeyProp)) y -= 1f;

            Vector3 direction = right * x + forward * z + Vector3.up * y;
            if (direction.sqrMagnitude > 0.001f)
            {
                direction.Normalize();
                float speed = WasdSpeed * (speedBoostEnabled ? SpeedBoostMultiplier : 1f);
                Vector3 delta = direction * (speed * Time.deltaTime);

                if (root != null)
                {
                    root.position += delta;
                }
                else if (body != null)
                {
                    body.transform.position += delta;
                }

                if (body != null)
                {
                    body.velocity = Vector3.zero;
                }
            }
        }

        private void CreatePlatform(Transform hand, InputDevice device, XRNode node, string side)
        {
            Vector3 spawnPos = Vector3.zero;
            bool hasPos = false;

            if (hand != null)
            {
                spawnPos = hand.position + Vector3.down * 0.16f;
                hasPos = true;
            }
            else if (device.isValid)
            {
                Vector3 localPos;
                if (device.TryGetFeatureValue(CommonUsages.devicePosition, out localPos))
                {
                    Transform origin = GetPlayerRoot();
                    spawnPos = (origin != null ? origin.TransformPoint(localPos) : localPos) + Vector3.down * 0.16f;
                    hasPos = true;
                }
            }

            if (!hasPos)
            {
                Logger.LogWarning("[MonkeFlightMod] Nao foi possivel obter posicao da mao (" + side + ") para criar plataforma.");
                return;
            }

            GameObject platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
            platform.name = "MonkeFlightPlatform_" + side;
            platform.transform.position = spawnPos;
            platform.transform.rotation = Quaternion.identity;
            platform.transform.localScale = new Vector3(0.38f, 0.075f, 0.38f);
            Renderer renderer = platform.GetComponent<Renderer>();
            if (renderer != null)
            {
                try
                {
                    Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                    if (shader == null) shader = Shader.Find("Unlit/Color");
                    if (shader != null) renderer.material = new Material(shader);
                    renderer.material.color = side == "Left"
                        ? new Color(0.2f, 0.75f, 1f, 1f)
                        : new Color(1f, 0.55f, 0.2f, 1f);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning("[MonkeFlightMod] Falha ao configurar material da plataforma: " + ex.Message);
                }
            }
            platforms.Enqueue(platform);
            while (platforms.Count > MaxPlatforms)
                Destroy(platforms.Dequeue());
            Destroy(platform, PlatformLifetime);
            Logger.LogInfo("[MonkeFlightMod] Plataforma criada (" + side + ") em " + spawnPos);
        }

        private void UpdateHandCache()
        {
            if (Time.unscaledTime < nextHandLookup && leftHand != null && rightHand != null) return;
            nextHandLookup = Time.unscaledTime + 1f;
            leftHand = FindTransform("leftHandTransform");
            rightHand = FindTransform("rightHandTransform");

            if (!loggedHandsFound && (leftHand != null || rightHand != null))
            {
                loggedHandsFound = true;
                Logger.LogInfo("[MonkeFlightMod] Maos localizadas: left=" + (leftHand != null) + ", right=" + (rightHand != null));
            }
        }

        private Transform FindTransform(string memberName)
        {
            Type taggerType = FindType("GorillaTagger");
            if (taggerType == null) return null;
            object tagger = ReadStatic(taggerType, "Instance");
            if (tagger == null) return null;
            return ReadMember(tagger, memberName) as Transform;
        }

        private Transform GetPlayerRoot()
        {
            if (playerRoot != null) return playerRoot;
            GetPlayerBody();
            if (playerRoot == null && Camera.main != null && Camera.main.transform.root != null)
            {
                playerRoot = Camera.main.transform.root;
            }
            return playerRoot;
        }

        private Rigidbody GetPlayerBody()
        {
            if (playerBody != null) return playerBody;
            if (Time.unscaledTime < nextPlayerLookup) return null;
            nextPlayerLookup = Time.unscaledTime + 2f;

            Type playerType = FindType("GorillaLocomotion.Player");
            if (playerType == null) return null;
            object player = ReadStatic(playerType, "Instance");
            Component component = player as Component;
            if (component == null) return null;

            playerRoot = component.transform;
            Collider bodyCollider = ReadMember(player, "bodyCollider") as Collider;
            if (bodyCollider != null && bodyCollider.attachedRigidbody != null)
                playerBody = bodyCollider.attachedRigidbody;
            else
                playerBody = component.GetComponent<Rigidbody>();
            if (playerBody == null) playerBody = component.GetComponentInChildren<Rigidbody>();

            if (!loggedPlayerFound && (playerRoot != null || playerBody != null))
            {
                loggedPlayerFound = true;
                Logger.LogInfo("[MonkeFlightMod] Player localizado com sucesso! root=" + (playerRoot != null) + ", body=" + (playerBody != null));
            }
            return playerBody;
        }

        private object ReadStatic(Type type, string name)
        {
            try
            {
                FieldInfo field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (field != null) return field.GetValue(null);
                PropertyInfo property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                return property != null ? property.GetValue(null, null) : null;
            }
            catch (Exception ex) { Logger.LogDebug("Reflection read failed: " + ex.Message); return null; }
        }

        private object ReadMember(object instance, string name)
        {
            if (instance == null) return null;
            try
            {
                Type type = instance.GetType();
                string key = type.FullName + "." + name;
                MemberInfo member;
                if (!memberCache.TryGetValue(key, out member))
                {
                    member = (MemberInfo)type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    memberCache[key] = member;
                }
                FieldInfo field = member as FieldInfo;
                if (field != null) return field.GetValue(instance);
                PropertyInfo property = member as PropertyInfo;
                return property != null ? property.GetValue(instance, null) : null;
            }
            catch (Exception ex) { Logger.LogDebug("Reflection member read failed: " + ex.Message); return null; }
        }

        private static Type FindType(string fullName)
        {
            Type type = Type.GetType(fullName + ", Assembly-CSharp");
            if (type != null) return type;
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                try { type = assemblies[i].GetType(fullName, false); if (type != null) return type; }
                catch { }
            }
            return null;
        }

        private static bool ReadTrigger(InputDevice device, Transform hand)
        {
            if (device.isValid)
            {
                float value;
                if (device.TryGetFeatureValue(CommonUsages.trigger, out value) && value >= TriggerThreshold)
                    return true;
                bool pressed;
                if (device.TryGetFeatureValue(CommonUsages.triggerButton, out pressed) && pressed)
                    return true;
            }
            return false;
        }

        private static bool ReadPrimaryButton(InputDevice device)
        {
            if (!device.isValid) return false;
            bool pressed;
            return device.TryGetFeatureValue(CommonUsages.primaryButton, out pressed) && pressed;
        }

        private static Vector2 ReadAxis(InputDevice device)
        {
            if (!device.isValid) return Vector2.zero;
            Vector2 value;
            return device.TryGetFeatureValue(CommonUsages.primary2DAxis, out value) ? value : Vector2.zero;
        }

        private void ResetGameplayState()
        {
            StopFlight();
            StopPcFlight();
            noClipEnabled = false;
            RestoreColliders();
            ClearPlatforms();
            previousA = false;
            previousPcFlyKey = false;
            previousLeftTrigger = false;
            previousRightTrigger = false;
            flyEnabled = false;
            pcFlyEnabled = false;
            platformsEnabled = false;
            wasdEnabled = false;
            speedBoostEnabled = false;
            cameraAnglesInitialized = false;
            playerBody = null;
            playerRoot = null;
            nextPlayerLookup = 0f;
            loggedPlayerFound = false;
        }

        private void StopFlight()
        {
            flightActive = false;
            if (!pcFlightActive && !noClipEnabled) RestoreGravity();
        }

        private void StopPcFlight()
        {
            pcFlightActive = false;
            if (!flightActive && !noClipEnabled) RestoreGravity();
        }

        private void RestoreGravity()
        {
            if (gravityCaptured && playerBody != null)
                playerBody.useGravity = originalUseGravity;
            gravityCaptured = false;
        }

        private void ClearPlatforms()
        {
            while (platforms.Count > 0)
            {
                GameObject item = platforms.Dequeue();
                if (item != null) Destroy(item);
            }
        }

        public override void OnDisable()
        {
            Logger.LogInfo("[MonkeFlightMod] OnDisable() chamado.");
            privateRoomConfirmed = false;
            ResetGameplayState();
            base.OnDisable();
        }

        private void OnDestroy()
        {
            Logger.LogInfo("[MonkeFlightMod] OnDestroy() chamado.");
            privateRoomConfirmed = false;
            ResetGameplayState();
        }
    }
}
