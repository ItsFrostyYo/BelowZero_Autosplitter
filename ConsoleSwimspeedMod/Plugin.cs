using BepInEx;
using UnityEngine;

namespace ConsoleSwimspeedMod
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.itsfrostyyo.subnautica.consoleswimspeed";
        public const string PluginName = "Console Swim Speed";
        public const string PluginVersion = "1.0.1";

        private const float ConsoleFixedTimestep = 0.02f;

        private MainGameController registeredController;

        private void LateUpdate()
        {
            MainGameController currentController = MainGameController.Instance;
            if (currentController != registeredController)
            {
                Deregister();
                registeredController = currentController;
                if (registeredController != null)
                {
                    registeredController.RegisterHighFixedTimestepBehavior(this);
                }
            }

            // Some builds reset the timestep after registration while loading a save.
            if (registeredController != null && Time.fixedDeltaTime != ConsoleFixedTimestep)
            {
                Time.fixedDeltaTime = ConsoleFixedTimestep;
            }
        }

        private void OnDestroy()
        {
            Deregister();
        }

        private void Deregister()
        {
            if (registeredController != null)
            {
                registeredController.DeregisterHighFixedTimestepBehavior(this);
                registeredController = null;
            }
        }
    }
}
