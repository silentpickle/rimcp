using RiMCP.Bridge;
using RiMCP.Command;
using RiMCP.Read;
using RiMCP.Util;
using UnityEngine;

namespace RiMCP
{
    internal sealed class RiMCPUnityDriver : MonoBehaviour
    {
        private static RiMCPUnityDriver instance;

        public static void EnsureStarted()
        {
            if (instance != null)
            {
                return;
            }

            BridgeRuntime.SetApplicationFocused(Application.isFocused);
            BridgeRuntime.SetRunInBackground(Application.runInBackground);
            UI.AgentActivity.Start();
            AppNap.HoldOff();
            GameObject gameObject = new GameObject("RiMCP Driver");
            DontDestroyOnLoad(gameObject);
            instance = gameObject.AddComponent<RiMCPUnityDriver>();
        }

        private void Update()
        {
            PlayTime.Sample();
            HiddenLongEvents.Update();
            PlainDepartures.Update();
            UnattendedPlay.Update();
            WindowOwners.Update();
            WindowTurns.Update();
            AdvanceRunner.Update();
            OperationRunner.Update();
            Interactions.Update();
            HistoryWatch.Update();
            SetupController.Update();
            FoodHistory.Update();
            FireHistory.Update();
            ThreatHistory.Update();
            OldGames.Update();
            UI.AgentActivity.Update();
            // Before requests, so a camera move asked this frame sees the player's latest move.
            CameraWatch.Sample();
            CameraFollow.Update();
            CameraTour.Update();
            CleanShot.Update();
            BridgeRuntime.ProcessMainThreadQueue();
            // Read after handling requests: set_game_settings may have just turned this off, and an
            // unfocused game stops calling Update before the next frame.
            BridgeRuntime.SetRunInBackground(Application.runInBackground);
            PlayTime.Sample();
        }

        private void OnApplicationFocus(bool focused)
        {
            BridgeRuntime.SetApplicationFocused(focused);
            PlayTime.Sample();
        }

        private void OnApplicationQuit()
        {
            BridgeRuntime.Stop();
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }
    }
}
