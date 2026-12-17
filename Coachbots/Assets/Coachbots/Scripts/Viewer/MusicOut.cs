using Coachbots.Audio;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>Feeds a MusicEngine to Unity's audio: a silent looping clip keeps the source alive, and the engine
    /// writes every sample in OnAudioFilterRead (on the audio thread).</summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class MusicOut : MonoBehaviour
    {
        [System.NonSerialized] public MusicEngine Engine;
        private bool _failed;

        public static MusicOut Create(Transform parent, MusicEngine engine)
        {
            var go = new GameObject("Music");
            go.transform.SetParent(parent, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.loop = true;
            src.clip = AudioClip.Create("silence", 1024, 1, AudioSettings.outputSampleRate, false);
            var output = go.AddComponent<MusicOut>();
            output.Engine = engine;
            src.Play();
            return output;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            MusicEngine e = Engine;
            if (e == null || _failed) { System.Array.Clear(data, 0, data.Length); return; }
            try { e.Render(data, channels); }
            catch (System.Exception ex)
            {
                _failed = true;
                System.Array.Clear(data, 0, data.Length);
                Debug.LogException(ex);
            }
        }
    }
}
