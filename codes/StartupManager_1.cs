using System;
using System.Diagnostics;
using UnityEngine;

namespace IAVA.Core
{
    /// <summary>
    /// Automatically starts Kokoro TTS server and IAVA conversation client
    /// when Unity enters Play mode. Stops both when Play mode exits.
    /// Attach to any GameObject in the scene (e.g. CharacterRig).
    /// </summary>
    public class StartupManager : MonoBehaviour
    {
        [Header("Python Paths")]
        [SerializeField] private string kokoroPython  = @"C:\kokoro_env\Scripts\python.exe";
        [SerializeField] private string kokoroScript  = @"C:\Users\HP\kokoro_server.py";
        [SerializeField] private string clientPython  = @"python";
        [SerializeField] private string clientScript  = @"C:\Users\HP\iava_client.py";

        [Header("Settings")]
        [SerializeField] private bool autoStartKokoro = true;
        [SerializeField] private bool autoStartClient = true;
        [SerializeField] private float startupDelaySeconds = 3f;

        private Process _kokoroProcess;
        private Process _clientProcess;

        private void Start()
        {
            if (autoStartKokoro) StartKokoro();
            if (autoStartClient) Invoke(nameof(StartClient), startupDelaySeconds);
        }

        private void OnDestroy()
        {
            StopAll();
        }

        private void OnApplicationQuit()
        {
            StopAll();
        }

        private void StartKokoro()
        {
            try
            {
                _kokoroProcess = StartProcess(kokoroPython, $"\"{kokoroScript}\"");
                UnityEngine.Debug.Log("[StartupManager] Kokoro server starting...");
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[StartupManager] Failed to start Kokoro: {ex.Message}");
            }
        }

        private void StartClient()
        {
            try
            {
                _clientProcess = StartProcess(clientPython, $"\"{clientScript}\"");
                UnityEngine.Debug.Log("[StartupManager] IAVA client starting...");
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[StartupManager] Failed to start client: {ex.Message}");
            }
        }

        private Process StartProcess(string executable, string arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName               = executable,
                Arguments              = arguments,
                UseShellExecute        = false,
                RedirectStandardOutput = false,
                RedirectStandardError  = false,
                CreateNoWindow         = false  // show window so you can see output
            };

            var process = new Process { StartInfo = psi };
            process.Start();
            return process;
        }

        private void StopAll()
        {
            StopProcess(_kokoroProcess, "Kokoro");
            StopProcess(_clientProcess, "Client");
        }

        private void StopProcess(Process process, string name)
        {
            if (process == null || process.HasExited) return;
            try
            {
                process.Kill();
                process.WaitForExit(2000);
                UnityEngine.Debug.Log($"[StartupManager] {name} stopped.");
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[StartupManager] Could not stop {name}: {ex.Message}");
            }
        }
    }
}
