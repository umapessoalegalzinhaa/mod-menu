using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using UnityEngine;
using UnityEngine.XR;
// GorillaLibrary provides backwards compatibility for these Utilla gamemode attributes.
using Utilla;

namespace MonkeFlightMod
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [ModdedGamemode]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string PluginGuid = "com.example.monkeflight";
        private const string PluginName = "Monke Flight + Platforms";
        private const string PluginVersion = "1.0.0";

        private const float TriggerThreshold = 0.72f;
        private const float FlightSpeed = 7.0f;
        private const int MaximumPlatforms = 18;

        private bool _inModdedRoom;
        private bool _showMenu;
        private bool _flyEnabled;
        private bool _platformsEnabled;
        private bool _flightActive;
        private bool _previousA;
        private bool _previousLeftTrigger;
        private bool _previousRightTrigger;

        private bool _gravityCaptured;
        private bool _originalUseGravity;
        private Rigidbody _playerBody;
        private readonly Queue<GameObject> _platforms = new Queue<GameObject>();
        private Rect _windowRect = new Rect(14f, 14f, 270f, 205f);

        private void Update()
        {
            // F3 only shows/hides the small desktop HUD. GorillaLibrary translates
            // the legacy Utilla-compatible gamemode callbacks used by this plugin.
            if (Input.GetKeyDown(KeyCode.F3))
                _showMenu = !_showMenu;

            if (!_inModdedRoom)
            {
                _previousA = false;
                _previousLeftTrigger = false;
                _previousRightTrigger = false;
                StopFlight();
                return;
            }

            InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

            bool leftTrigger = ReadTrigger(left);
            bool rightTrigger = ReadTrigger(right);

            if (_platformsEnabled)
            {
                if (leftTrigger && !_previousLeftTrigger)
                    SpawnPlatform(GetHandTransform(true), "Left");

                if (rightTrigger && !_previousRightTrigger)
                    SpawnPlatform(GetHandTransform(false), "Right");
            }

            _previousLeftTrigger = leftTrigger;
            _previousRightTrigger = rightTrigger;

            bool aPressed = ReadPrimaryButton(right);
            if (_flyEnabled && aPressed && !_previousA)
                _flightActive = !_flightActive;
            _previousA = aPressed;

            if (_flightActive && _flyEnabled)
                UpdateFlight(left, right);
            else
                RestoreGravity();
        }

        private void OnGUI()
        {
            if (!_showMenu)
                return;

            _windowRect = GUI.Window(741203, _windowRect, DrawMenu, "MONKE FLIGHT");
        }

        private void DrawMenu(int windowId)
        {
            GUILayout.BeginVertical();
            GUILayout.Label(_inModdedRoom
                ? "Status: sala modificada detectada"
                : "Status: entre em uma sala modded");

            if (GUILayout.Button("Fly: " + (_flyEnabled ? "ON" : "OFF")))
            {
                _flyEnabled = !_flyEnabled;
                if (!_flyEnabled)
                    StopFlight();
            }

            if (GUILayout.Button("Platforms: " + (_platformsEnabled ? "ON" : "OFF")))
            {
                _platformsEnabled = !_platformsEnabled;
                if (!_platformsEnabled)
                    ClearPlatforms();
            }

            GUILayout.Label("A (controle direito): liga/desliga o voo");
            GUILayout.Label("Analógico esquerdo: direção");
            GUILayout.Label("Analógico direito: subir/descer");
            GUILayout.Label("Trigger: cria uma plataforma sob a mão");
            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        [ModdedGamemodeJoin]
        public void OnModdedRoomJoin(string gamemode)
        {
            _inModdedRoom = true;
            Logger.LogInfo("Monke Flight enabled in a GorillaLibrary-compatible modded room.");
        }

        [ModdedGamemodeLeave]
        public void OnModdedRoomLeave(string gamemode)
        {
            _inModdedRoom = false;
            _flightActive = false;
            _flyEnabled = false;
            _platformsEnabled = false;
            RestoreGravity();
            ClearPlatforms();
        }

        private void OnDisable()
        {
            _inModdedRoom = false;
            _flightActive = false;
            RestoreGravity();
            ClearPlatforms();
        }

        private static bool ReadTrigger(InputDevice device)
        {
            if (!device.isValid)
                return false;

            float value;
            return device.TryGetFeatureValue(CommonUsages.trigger, out value)
                && value >= TriggerThreshold;
        }

        private static bool ReadPrimaryButton(InputDevice device)
        {
            if (!device.isValid)
                return false;

            bool pressed;
            return device.TryGetFeatureValue(CommonUsages.primaryButton, out pressed) && pressed;
        }

        private void UpdateFlight(InputDevice left, InputDevice right)
        {
            if (_playerBody == null)
                _playerBody = FindLocalPlayerBody();

            if (_playerBody == null)
                return;

            if (!_gravityCaptured)
            {
                _originalUseGravity = _playerBody.useGravity;
                _gravityCaptured = true;
            }

            _playerBody.useGravity = false;

            Vector2 leftAxis = ReadPrimaryAxis(left);
            Vector2 rightAxis = ReadPrimaryAxis(right);

            Transform view = Camera.main != null ? Camera.main.transform : null;
            Vector3 forward = view != null ? view.forward : Vector3.forward;
            Vector3 rightDirection = view != null ? view.right : Vector3.right;
            forward.y = 0f;
            rightDirection.y = 0f;

            if (forward.sqrMagnitude > 0.001f)
                forward.Normalize();
            if (rightDirection.sqrMagnitude > 0.001f)
                rightDirection.Normalize();

            Vector3 horizontal = (forward * leftAxis.y) + (rightDirection * leftAxis.x);
            Vector3 vertical = Vector3.up * rightAxis.y;
            Vector3 desiredVelocity = (horizontal + vertical) * FlightSpeed;
            _playerBody.velocity = Vector3.ClampMagnitude(desiredVelocity, FlightSpeed);
        }

        private static Vector2 ReadPrimaryAxis(InputDevice device)
        {
            if (!device.isValid)
                return Vector2.zero;

            Vector2 axis;
            return device.TryGetFeatureValue(CommonUsages.primary2DAxis, out axis)
                ? axis
                : Vector2.zero;
        }

        private void StopFlight()
        {
            _flightActive = false;
            RestoreGravity();
        }

        private void RestoreGravity()
        {
            if (_gravityCaptured && _playerBody != null)
                _playerBody.useGravity = _originalUseGravity;

            _gravityCaptured = false;
            _playerBody = null;
        }

        private static Transform GetHandTransform(bool leftHand)
        {
            Type taggerType = FindType("GorillaTagger");
            if (taggerType == null)
                return null;

            object tagger = ReadStaticMember(taggerType, "Instance");
            if (tagger == null)
                return null;

            object value = ReadMember(tagger, leftHand ? "leftHandTransform" : "rightHandTransform");
            return value as Transform;
        }

        private static Rigidbody FindLocalPlayerBody()
        {
            Type playerType = FindType("GorillaLocomotion.Player");
            if (playerType == null)
                return null;

            object player = ReadStaticMember(playerType, "Instance");
            Component playerComponent = player as Component;
            if (playerComponent == null)
                return null;

            object bodyColliderValue = ReadMember(player, "bodyCollider");
            Collider bodyCollider = bodyColliderValue as Collider;
            if (bodyCollider != null && bodyCollider.attachedRigidbody != null)
                return bodyCollider.attachedRigidbody;

            Rigidbody body = playerComponent.GetComponent<Rigidbody>();
            if (body == null)
                body = playerComponent.GetComponentInChildren<Rigidbody>();
            if (body == null)
                body = playerComponent.GetComponentInParent<Rigidbody>();

            return body;
        }

        private static Type FindType(string fullName)
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type found = assemblies[i].GetType(fullName, false);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static object ReadStaticMember(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            FieldInfo field = type.GetField(name, flags);
            if (field != null)
                return field.GetValue(null);

            PropertyInfo property = type.GetProperty(name, flags);
            return property != null ? property.GetValue(null, null) : null;
        }

        private static object ReadMember(object instance, string name)
        {
            if (instance == null)
                return null;

            Type type = instance.GetType();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            FieldInfo field = type.GetField(name, flags);
            if (field != null)
                return field.GetValue(instance);

            PropertyInfo property = type.GetProperty(name, flags);
            return property != null ? property.GetValue(instance, null) : null;
        }

        private void SpawnPlatform(Transform hand, string handName)
        {
            if (hand == null)
                return;

            while (_platforms.Count >= MaximumPlatforms)
            {
                GameObject oldest = _platforms.Dequeue();
                if (oldest != null)
                    Destroy(oldest);
            }

            GameObject platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
            platform.name = "MonkeFlightPlatform_" + handName;
            platform.transform.position = hand.position + Vector3.down * 0.08f;
            platform.transform.rotation = Quaternion.identity;
            platform.transform.localScale = new Vector3(0.38f, 0.055f, 0.38f);

            Renderer renderer = platform.GetComponent<Renderer>();
            if (renderer != null)
                renderer.material.color = new Color(0.18f, 0.72f, 0.95f, 1f);

            _platforms.Enqueue(platform);
        }

        private void ClearPlatforms()
        {
            while (_platforms.Count > 0)
            {
                GameObject platform = _platforms.Dequeue();
                if (platform != null)
                    Destroy(platform);
            }
        }
    }
}
