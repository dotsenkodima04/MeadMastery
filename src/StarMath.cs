using System;
using System.Globalization;
using System.Linq;

namespace MeadMastery
{
    /// <summary>
    /// Математика шансів зірок. Навмисно без залежностей від Unity та гри,
    /// щоб формулу можна було перевірити окремою консольною програмою.
    ///
    /// Каскад: пляшка стартує з 1★ і по черзі пробує кроки на 2★, 3★, 4★, 5★;
    /// перша невдача зупиняє каскад. Шанс кроку:
    ///
    ///     chance = cap × t^exponent × scale,   t = (skill − milestone) / (100 − milestone)
    ///
    ///  • milestone — рубіж навички, з якого крок відкривається (0 / 25 / 50 / 75);
    ///  • cap       — шанс кроку на навичці 100 (1 / 0.75 / 0.55 / 0.30);
    ///  • exponent  — форма кривої: 1 = пряма, менше 1 = ривок одразу після рубежу,
    ///                більше 1 = розгін ближче до 100.
    /// </summary>
    public static class StarMath
    {
        public const int MaxStars = 5;
        public const int StepCount = MaxStars - 1;
        public const double MaxSkill = 100.0;

        public const string DefaultMilestonesCsv = "0,25,50,75";
        public const string DefaultCapsCsv = "1,0.75,0.55,0.3";
        public const double DefaultExponent = 0.7;

        public static readonly double[] DefaultMilestones = { 0, 25, 50, 75 };
        public static readonly double[] DefaultCaps = { 1.0, 0.75, 0.55, 0.30 };

        public static double StepChance(double skill, double milestone, double cap, double exponent, double scale)
        {
            if (skill <= milestone) return 0.0;

            double span = MaxSkill - milestone;
            double t = span <= 0.0 ? 1.0 : Math.Min(1.0, (skill - milestone) / span);
            double p = Math.Max(0.05, Math.Min(10.0, exponent));

            double chance = cap * Math.Pow(t, p) * scale;
            return Math.Max(0.0, Math.Min(1.0, chance));
        }

        /// <summary>Шанси чотирьох кроків (на 2★, 3★, 4★, 5★) для заданої навички.</summary>
        public static double[] StepChances(double skill, double[] milestones, double[] caps, double exponent, double scale)
        {
            var result = new double[StepCount];
            for (int i = 0; i < StepCount; i++)
            {
                result[i] = StepChance(skill, milestones[i], caps[i], exponent, scale);
            }
            return result;
        }

        /// <summary>Частка пляшок кожної зірковості (індекс 0 = 1★ … 4 = 5★) за шансами кроків.</summary>
        public static double[] Distribution(double[] stepChances)
        {
            var result = new double[stepChances.Length + 1];
            double alive = 1.0;
            for (int i = 0; i < stepChances.Length; i++)
            {
                result[i] = alive * (1.0 - stepChances[i]);
                alive *= stepChances[i];
            }
            result[stepChances.Length] = alive;
            return result;
        }

        /// <summary>Каскадний кидок. random01 повертає число з [0, 1).</summary>
        public static int Roll(double[] stepChances, Func<double> random01)
        {
            int stars = 1;
            for (int i = 0; i < stepChances.Length && stars < MaxStars; i++)
            {
                if (random01() >= stepChances[i]) break;
                stars++;
            }
            return stars;
        }

        /// <summary>
        /// Розбирає список із конфігу: елементи через кому або крапку з комою, дробова частина через крапку.
        /// Повертає false, якщо список не розібрався або має не ту кількість елементів.
        /// </summary>
        public static bool TryParseList(string csv, int expectedCount, out double[] values)
        {
            values = null;
            try
            {
                double[] parsed = (csv ?? "")
                    .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => double.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture))
                    .ToArray();
                if (parsed.Length != expectedCount) return false;
                values = parsed;
                return true;
            }
            catch (FormatException) { return false; }
            catch (OverflowException) { return false; }
        }
    }
}
