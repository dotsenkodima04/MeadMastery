using UnityEngine;

namespace MeadMastery
{
    /// <summary>
    /// Справжній ігровий дим від жару під бочкою: ті самі клуби, що й у ванільного вогнища.
    /// Вони впираються у стіни й дах, збираються під стелею без витяжки, і в них можна вчадіти.
    ///
    /// Чому не ванільний SmokeSpawner: той пускає дим лише з власної позиції, а жар лежить усередині
    /// колайдера бочки, а його перевірка бачить лише інший дим, не стіни. Тут є кілька точок довкола
    /// бочки, і дим виходить із першої вільної (якщо бочка стоїть боком до стіни, він піде з іншого боку). Решта — як у SmokeSpawner.Spawn:
    /// лише поруч із гравцем, із загальним обмеженням на кількість клубів у світі.
    /// Дим, як і ванільний, не мережевий: кожен клієнт рахує його сам.
    /// </summary>
    public class BarrelSmoke : MonoBehaviour
    {
        private const float MaxPlayerDistance = 64f; // SmokeSpawner.m_minPlayerDistance
        private const int MaxGlobalSmoke = 100;      // SmokeSpawner.m_maxGlobalSmoke

        public GameObject m_smokePrefab;
        public LayerMask m_testMask;
        public float m_testRadius = 0.15f;
        public float m_interval = 1.2f;
        public Transform[] m_points;

        // Стіни, підлога, земля — як Fermenter/Player m_solidRayMask
        private static int s_solidMask;

        private void OnEnable()
        {
            InvokeRepeating(nameof(Spawn), Random.Range(0.3f, m_interval), m_interval);
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(Spawn));
        }

        private void Spawn()
        {
            if (m_smokePrefab == null || m_points == null) return;

            Player player = Player.m_localPlayer;
            if (player == null || Vector3.Distance(player.transform.position, transform.position) > MaxPlayerDistance) return;

            if (s_solidMask == 0) s_solidMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain");

            foreach (Transform point in m_points)
            {
                if (point == null) continue;
                // Точка зайнята димом, що не розвіявся (перевірка ванільного вогнища), або стіною чи сусідньою спорудою
                if (Physics.CheckSphere(point.position, m_testRadius, m_testMask.value | s_solidMask)) continue;

                if (Smoke.GetTotalSmoke() > MaxGlobalSmoke) Smoke.FadeOldest();
                Instantiate(m_smokePrefab, point.position, Random.rotation);
                return;
            }
        }
    }
}
