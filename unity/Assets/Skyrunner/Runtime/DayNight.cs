using Skyrunner.Sim.Empire;
using UnityEngine;

namespace Skyrunner.Client
{
    /// <summary>
    /// The sun and the sky follow the game's clock (<see cref="Game.HourOfDay"/>): it rises in the east at 06:00, stands
    /// at its height at 13:00 and sets in the west at 20:00, the hours the sim calls night. The light warms near the
    /// horizon, a dim blue moon stands in at night, and the haze thickens at dawn. Read-only: it never touches the sim.
    /// </summary>
    public sealed class DayNight : MonoBehaviour
    {
        public GameRunner? runner;
        public Light? sun;
        /// <summary>The highest the sun climbs, in degrees (about 37° N in midwinter is 30°, midsummer 76°: a mild autumn).</summary>
        public float maxElevation = 58f;
        public float sunIntensity = 1.6f;
        public float moonIntensity = 0.12f;
        /// <summary>The hour the sim shows when no game is running.</summary>
        public float idleHour = 14f;

        private static readonly Color Noon = new Color(1f, 0.96f, 0.9f);
        private static readonly Color Low = new Color(1f, 0.62f, 0.36f);
        private static readonly Color Moon = new Color(0.55f, 0.65f, 0.9f);
        private static readonly Color DayFog = new Color(0.72f, 0.78f, 0.84f);
        private static readonly Color DuskFog = new Color(0.85f, 0.6f, 0.45f);
        private static readonly Color NightFog = new Color(0.04f, 0.06f, 0.1f);

        private void Start()
        {
            if (runner == null)
                runner = FindAnyObjectByType<GameRunner>();
            if (sun == null)
                sun = RenderSettings.sun;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
        }

        private void Update()
        {
            Game? g = runner != null ? runner.Game : null;
            float hour = g != null ? (float)g.HourOfDay : idleHour;
            Apply(hour);
        }

        /// <summary>The sun's elevation in degrees for an hour: 0 at 06:00 and 20:00, highest at 13:00, below the horizon at night.</summary>
        public float Elevation(float hour)
        {
            float day = (hour - 6f) / 14f; // 0 at sunrise, 1 at sunset
            return day >= 0f && day <= 1f ? Mathf.Sin(day * Mathf.PI) * maxElevation : -10f;
        }

        public void Apply(float hour)
        {
            float day = Mathf.Clamp01((hour - 6f) / 14f);
            float elev = Elevation(hour);
            float lowness = 1f - Mathf.Clamp01(elev / 25f); // 1 at the horizon, 0 from 25° up
            bool up = elev > 0f;
            if (sun != null)
            {
                // Azimuth sweeps east (90°) through south (180°) to west (270°); the moon takes the opposite side.
                float az = up ? Mathf.Lerp(90f, 270f, day) : 200f;
                float el = up ? elev : 35f;
                sun.transform.rotation = Quaternion.Euler(el, az - 180f, 0f);
                sun.color = up ? Color.Lerp(Noon, Low, lowness) : Moon;
                sun.intensity = up ? sunIntensity * Mathf.Lerp(1f, 0.45f, lowness) : moonIntensity;
                sun.shadowStrength = up ? 0.85f : 0.4f;
            }
            float light = up ? Mathf.Lerp(1f, 0.55f, lowness) : 0.18f;
            RenderSettings.ambientIntensity = light;
            Color fog = up ? Color.Lerp(DayFog, DuskFog, lowness * 0.8f) : NightFog;
            RenderSettings.fogColor = fog;
            // Haze: further at noon, closer at dawn and dusk; one unit is 100 m.
            RenderSettings.fogStartDistance = up ? Mathf.Lerp(220f, 120f, lowness) : 90f;
            RenderSettings.fogEndDistance = up ? Mathf.Lerp(900f, 520f, lowness) : 480f;
            Material? sky = RenderSettings.skybox;
            if (sky != null && sky.HasProperty("_Exposure"))
                sky.SetFloat("_Exposure", up ? Mathf.Lerp(1.2f, 0.7f, lowness) : 0.08f);
        }

        /// <summary>True from 20:00 to 06:00, as the sim's <see cref="Game.Night"/>.</summary>
        public static bool IsNight(float hour) => hour < 6f || hour >= 20f;
    }
}
