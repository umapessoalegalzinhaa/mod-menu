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
        private const string PluginVersion = "1.2.0";
        private const float TriggerThreshold = 0.65f;
        private const float FlightSpeed = 7.5f;
        private const float WasdSpeed = 6.5f;
        private const float SpeedBoostMultiplier = 1.6f;
        private const float CameraLookSensitivity = 0.2f;
        private const float KeyTurnSpeed = 110f;
        private const int MaxPlatforms = 16;
        private const float PlatformLifetime = 12f;

        private bool menuOpen;
        private bool privateRoomConfirmed;
        private bool flyEnabled;
        private bool platformsEnabled;
        private bool wasdEnabled;
        private bool speedBoostEnabled;
        private bool flightActive;
        private bool previousA;
        private bool previousLeftTrigger;
        private bool previousRightTrigger;
        private bool gravityCaptured;
        private bool originalUseGravity;
        private bool loggedFirstUpdate;
        private bool loggedFirstGui;
        private bool loggedPlayerFound;
        private bool loggedHandsFound;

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

        private Rect windowRect = new Rect(30f, 30f, 480f, 550f);

        private bool inputSystemChecked;
        private PropertyInfo keyboardCurrentProp;
        private PropertyInfo mouseCurrentProp;
        private PropertyInfo f3KeyProp;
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

                    if (IsLeftMousePressedThisFrame())
                    {
                        Vector2 mousePos = GetGuiMousePosition();
                        HandleMenuClickFallback(mousePos);
                    }
                }

                if (!privateRoomConfirmed)
                {
                    ResetGameplayState();
                    return;
                }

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

                if (flightActive && flyEnabled)
                    ApplyFlight(left, right);
                else
                    RestoreGravity();

                if (wasdEnabled)
                    ApplyWasdAndCamera();

                if (speedBoostEnabled && !flightActive)
                    ApplySpeedBoost(left);
            }
            catch (Exception ex)
            {
                Logger.LogError("[MonkeFlightMod] Erro durante Update(): " + ex);
            }
        }

        private void HandleMenuClickFallback(Vector2 guiPos)
        {
            if (!windowRect.Contains(guiPos)) return;

            float localX = guiPos.x - windowRect.x;
            float localY = guiPos.y - windowRect.y;
            Logger.LogInfo("[MonkeFlightMod] Clique detectado dentro da janela em (" + localX.ToString("F0") + ", " + localY.ToString("F0") + ").");

            if (localY >= 100f && localY <= 136f)
            {
                privateRoomConfirmed = !privateRoomConfirmed;
                Logger.LogInfo("[MonkeFlightMod] Toggle sala privada via clique: " + privateRoomConfirmed);
                return;
            }

            if (!privateRoomConfirmed) return;

            if (localY >= 145f && localY <= 188f)
            {
                flyEnabled = !flyEnabled;
                if (!flyEnabled) StopFlight();
                Logger.LogInfo("[MonkeFlightMod] Fly alterado via clique: " + flyEnabled);
            }
            else if (localY >= 192f && localY <= 235f)
            {
                platformsEnabled = !platformsEnabled;
                if (!platformsEnabled) ClearPlatforms();
                Logger.LogInfo("[MonkeFlightMod] Plataformas alterado via clique: " + platformsEnabled);
            }
            else if (localY >= 239f && localY <= 282f)
            {
                wasdEnabled = !wasdEnabled;
                cameraAnglesInitialized = false;
                Logger.LogInfo("[MonkeFlightMod] WASD alterado via clique: " + wasdEnabled);
            }
            else if (localY >= 286f && localY <= 329f)
            {
                DisconnectLobby();
            }
            else if (localY >= 333f && localY <= 376f)
            {
                speedBoostEnabled = !speedBoostEnabled;
                Logger.LogInfo("[MonkeFlightMod] Speed Boost alterado via clique: " + speedBoostEnabled);
            }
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
            return (bool)wasPressedThisFrame
