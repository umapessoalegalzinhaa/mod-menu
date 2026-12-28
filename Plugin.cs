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
        private const string PluginVersion = "1.1.0";
        private const float TriggerThreshold = 0.72f;
        private const float FlightSpeed = 5.5f;
        private const float WasdSpeed = 6.0f;
        private const int MaxPlatforms = 16;
        private const float PlatformLifetime = 12f;

        private bool menuOpen;
        private bool privateRoomConfirmed;
        private bool flyEnabled;
        private bool platformsEnabled;
        private bool wasdEnabled;
        private bool flightActive;
        private bool previousA;
        private bool previousLeftTrigger;
        private bool previousRightTrigger;
        private bool gravityCaptured;
        private bool originalUseGravity;
        private bool loggedFirstUpdate;
        private bool loggedFirstGui;
        private bool loggedPlayerFound;

        private Rigidbody playerBody;
        private Transform playerRoot;
        private float nextPlayerLookup;
        private float nextHandLookup;
        private Transform leftHand;
        private Transform rightHand;
        private readonly Queue<GameObject> platforms = new Queue<GameObject>();
        private readonly Dictionary<string, MemberInfo> memberCache = new Dictionary<string, MemberInfo>();

        private Rect windowRect = new Rect(30f, 30f, 460f, 430f);

        // Cache do novo Unity Input System (Keyboard.current) via Reflection
        private bool inputSystemChecked;
        private PropertyInfo keyboardCurrentProp;
        private PropertyInfo f3KeyProp;
        private PropertyInfo wKeyProp;
        private PropertyInfo aKeyProp;
        private PropertyInfo sKeyProp;
        private PropertyInfo dKeyProp;
        private PropertyInfo spaceKeyProp;
        private PropertyInfo leftCtrlKeyProp;
        private PropertyInfo wasPressedThisFrameProp;
        private PropertyInfo isPressedProp;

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

                if (!privateRoomConfirmed)
                {
                    ResetGameplayState();
                    return;
                }

                UpdateHandCache();
                InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

                bool leftTrigger = ReadTrigger(left);
                bool rightTrigger = ReadTrigger(right);

                if (platformsEnabled)
                {
                    if (leftTrigger && !previousLeftTrigger) CreatePlatform(leftHand, "Left");
                    if (rightTrigger && !previousRightTrigger) CreatePlatform(rightHand, "Right");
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
                    ApplyWasd();
            }
            catch (Exception ex)
            {
                Logger.LogError("[MonkeFlightMod] Erro durante Update(): " + ex);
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
                    spaceKeyProp = keyboardType.GetProperty("spaceKey", BindingFlags.Public | BindingFlags.Instance);
                    leftCtrlKeyProp = keyboardType.GetProperty("leftCtrlKey", BindingFlags.Public | BindingFlags.Instance);
                    Logger.LogInfo("[MonkeFlightMod] Unity Input System (Keyboard) conectado com sucesso via Reflection.");
                }
                else
                {
                    Logger.LogWarning("[MonkeFlightMod] UnityEngine.InputSystem.Keyboard nao encontrado.");
                }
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
