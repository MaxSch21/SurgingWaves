using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SurgingWaves.Radio
{
    public sealed class RadioController : MonoBehaviour
    {
        [Serializable]
        public sealed class Station
        {
            public string frequency = "93,4 MHz";
            [TextArea(1, 3)] public string info = "No Info";
            public AudioClip audioTrack;
            [Min(0f), Tooltip("Startversatz des durchlaufenden Programms in Sekunden.")]
            public float startOffset;
        }

        [Serializable]
        public sealed class BroadcastEvent : UnityEvent<AudioClip> { }

        private sealed class Broadcast
        {
            public AudioClip clip;
            public string info;
        }

        private const int MaximumStations = 5;

        [Header("Sender")]
        [SerializeField, Tooltip("Bis zu fünf Sender, von links nach rechts. Nur 5 Einträge")]
        private Station[] stations =
        {
            new Station { frequency = "89,1 MHz" },
            new Station { frequency = "93,4 MHz" },
            new Station { frequency = "96,9 MHz" },
            new Station { frequency = "99,7 MHz" },
            new Station { frequency = "102,1 MHz" }
        };
        [SerializeField, Tooltip("Zusätzlicher zufälliger Startversatz pro Sender, damit nicht alle Programme bei 0 beginnen.")]
        private bool randomizeStartOffsets = true;

        [Header("Audio")]
        [SerializeField] private AudioSource stationAudio;
        [SerializeField] private AudioSource switchAudio;
        [SerializeField] private AudioClip stationChangeClip;

        [Header("Störung")]
        [SerializeField, Tooltip("Optional. Ohne Zuweisung wird Switch Audio verwendet.")]
        private AudioSource noiseAudio;
        [SerializeField] private AudioClip noiseClip;
        [SerializeField, Range(0f, 1f), Tooltip("Lautstärke des Programms während einer Störung (relativ).")]
        private float interferenceVolume = 0.15f;
        [SerializeField, Tooltip("ForceBroadcast schaltet ein ausgeschaltetes Radio ein.")]
        private bool forcePowersOn = true;

        [Header("Anzeige")]
        [SerializeField] private Text frequencyText;
        [SerializeField] private Text infoText;
        [SerializeField] private Image[] stationLights;
        [SerializeField] private Color lightOnColor = new Color(1f, 0.13f, 0.5f);
        [SerializeField] private Color lightOffColor = new Color(0.27f, 0.18f, 0.22f);

        [Header("Events")]
        [Tooltip("Ein Sonderbeitrag wurde vollständig angehört.")]
        public BroadcastEvent onBroadcastFinished = new BroadcastEvent();

        private readonly Broadcast[] broadcasts = new Broadcast[MaximumStations];
        private readonly float[] randomOffsets = new float[MaximumStations];
        private bool isOn;
        private int stationIndex;
        private bool playingBroadcast;
        private float programStartTime;
        private float baseVolume = 1f;
        private float interferenceUntil;
        private int switchAfterInterference = -1;

        public bool IsOn => isOn;
        public int CurrentStation => stationIndex;
        public bool IsInterfering => interferenceUntil > 0f;
        public int StationCount => stations == null ? 0 : Mathf.Min(stations.Length, MaximumStations);
        private AudioSource NoiseSource => noiseAudio != null ? noiseAudio : switchAudio;

        private void Awake()
        {
            programStartTime = Time.time;
            if (stationAudio != null) baseVolume = stationAudio.volume;
            for (int i = 0; i < StationCount; i++)
            {
                AudioClip clip = stations[i] != null ? stations[i].audioTrack : null;
                randomOffsets[i] = randomizeStartOffsets && clip != null ? UnityEngine.Random.Range(0f, clip.length) : 0f;
            }
        }

        private void OnEnable()
        {
            RefreshDisplay();
            PlayStation();
        }

        private void OnDisable()
        {
            playingBroadcast = false;
            if (stationAudio != null) stationAudio.Stop();
            if (switchAudio != null) switchAudio.Stop();
            if (noiseAudio != null) noiseAudio.Stop();
            RefreshDisplay();
        }

        private void Update()
        {
            if (interferenceUntil > 0f && Time.time >= interferenceUntil) EndInterference();

            // A special broadcast has played to its end: mark it as heard and return to the program.
            if (playingBroadcast && isOn && stationAudio != null && !stationAudio.isPlaying)
            {
                Broadcast finished = broadcasts[stationIndex];
                broadcasts[stationIndex] = null;
                playingBroadcast = false;
                RefreshDisplay();
                PlayStation();
                if (finished != null) onBroadcastFinished.Invoke(finished.clip);
            }
        }

        public void SetPower(bool value)
        {
            if (isOn == value) return;
            isOn = value;
            if (switchAudio != null) switchAudio.Stop();
            RefreshDisplay();
            PlayStation();
            UpdateNoise();
        }

        public void NextStation()
        {
            if (!isActiveAndEnabled || !isOn || StationCount == 0) return;
            SwitchTo((stationIndex + 1) % StationCount);
        }

        /// <summary>
        /// Queues a special broadcast on a station (0-based). It starts from the beginning whenever the station
        /// is selected and counts as heard only once played to the end. Plays immediately if already tuned in.
        /// </summary>
        public void QueueBroadcast(int station, AudioClip clip, string info = null)
        {
            if (station < 0 || station >= StationCount || clip == null) return;
            broadcasts[station] = new Broadcast { clip = clip, info = info };
            if (isOn && station == stationIndex && isActiveAndEnabled)
            {
                RefreshDisplay();
                PlayStation();
            }
        }

        /// <summary>Queues a broadcast, plays static noise and then switches to the station automatically.</summary>
        public void ForceBroadcast(int station, AudioClip clip, string info = null, float noiseSeconds = 2f)
        {
            if (station < 0 || station >= StationCount || clip == null) return;
            broadcasts[station] = new Broadcast { clip = clip, info = info };
            if (!isOn && forcePowersOn) SetPower(true);
            if (noiseSeconds > 0f)
            {
                switchAfterInterference = station;
                Interference(noiseSeconds);
            }
            else SwitchTo(station);
        }

        public void CancelBroadcast(int station)
        {
            if (station < 0 || station >= StationCount || broadcasts[station] == null) return;
            broadcasts[station] = null;
            if (station == stationIndex && playingBroadcast)
            {
                RefreshDisplay();
                PlayStation();
            }
        }

        public bool HasPendingBroadcast(int station) =>
            station >= 0 && station < StationCount && broadcasts[station] != null;

        /// <summary>Static noise for a few seconds while the program is muffled, e.g. when the creature passes.</summary>
        public void Interference(float seconds)
        {
            if (seconds <= 0f) return;
            interferenceUntil = Mathf.Max(interferenceUntil, Time.time + seconds);
            if (stationAudio != null) stationAudio.volume = baseVolume * interferenceVolume;
            UpdateNoise();
        }

        private void EndInterference()
        {
            interferenceUntil = 0f;
            if (stationAudio != null) stationAudio.volume = baseVolume;
            UpdateNoise();
            if (switchAfterInterference < 0) return;
            int station = switchAfterInterference;
            switchAfterInterference = -1;
            if (isOn && isActiveAndEnabled) SwitchTo(station);
        }

        private void SwitchTo(int station)
        {
            stationIndex = station;
            RefreshDisplay();
            PlayStation();
            // Skip the click while static noise is playing on the same source, so the noise is not cut off.
            bool noiseOnSwitchSource = IsInterfering && noiseClip != null && NoiseSource == switchAudio;
            if (switchAudio != null && stationChangeClip != null && !noiseOnSwitchSource)
            {
                switchAudio.Stop();
                switchAudio.PlayOneShot(stationChangeClip);
            }
        }

        private void UpdateNoise()
        {
            AudioSource source = NoiseSource;
            if (source == null || noiseClip == null) return;
            bool audible = IsInterfering && isOn && isActiveAndEnabled;
            if (audible && (!source.isPlaying || source.clip != noiseClip))
            {
                source.clip = noiseClip;
                source.loop = true;
                source.Play();
            }
            else if (!audible && source.clip == noiseClip)
            {
                source.Stop();
                source.clip = null;
            }
        }

        private void PlayStation()
        {
            playingBroadcast = false;
            if (stationAudio == null) return;
            stationAudio.Stop();
            stationAudio.clip = null;
            if (!isActiveAndEnabled || !isOn || StationCount == 0) return;

            stationIndex = Mathf.Clamp(stationIndex, 0, StationCount - 1);
            Broadcast broadcast = broadcasts[stationIndex];
            if (broadcast != null && broadcast.clip != null)
            {
                // Special broadcasts always start from the beginning.
                stationAudio.clip = broadcast.clip;
                stationAudio.loop = false;
                stationAudio.timeSamples = 0;
                stationAudio.Play();
                playingBroadcast = true;
                return;
            }

            Station station = stations[stationIndex];
            stationAudio.clip = station != null ? station.audioTrack : null;
            stationAudio.loop = true;
            if (stationAudio.clip == null) return;
            // Continuous program: the position follows game time, as if the station had been running all along.
            stationAudio.timeSamples = ProgramSamples(stationIndex, stationAudio.clip);
            stationAudio.Play();
        }

        private int ProgramSamples(int index, AudioClip clip)
        {
            if (clip.samples <= 0 || clip.frequency <= 0) return 0;
            double seconds = Time.time - programStartTime + stations[index].startOffset + randomOffsets[index];
            long samples = (long)(seconds * clip.frequency);
            return (int)(samples % clip.samples);
        }

        private void RefreshDisplay()
        {
            bool showStation = isActiveAndEnabled && isOn && StationCount > 0;
            if (StationCount > 0) stationIndex = Mathf.Clamp(stationIndex, 0, StationCount - 1);
            Station station = showStation ? stations[stationIndex] : null;
            Broadcast broadcast = showStation ? broadcasts[stationIndex] : null;
            if (frequencyText != null) frequencyText.text = station != null ? station.frequency : string.Empty;
            if (infoText != null)
            {
                string info = broadcast != null && !string.IsNullOrWhiteSpace(broadcast.info) ? broadcast.info
                    : station == null || string.IsNullOrWhiteSpace(station.info) ? "No Info" : station.info;
                infoText.text = showStation ? info : string.Empty;
            }

            if (stationLights == null) return;
            for (int i = 0; i < stationLights.Length; i++)
                if (stationLights[i] != null)
                    stationLights[i].color = showStation && i == stationIndex ? lightOnColor : lightOffColor;
        }
    }
}
