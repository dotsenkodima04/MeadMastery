# MeadMastery

Переробка системи медовух для Valheim: зіркова якість 1–5★, навичка Fermenting, бочки загущення та розбавлення.

- `GUIDE.md` — інструкція для гравця, поточний стан проєкту, чеклісти перевірки.
- `SPEC.md` — специфікація функціоналу.

## Вимоги

- **Valheim 1.0** або новіше
- **BepInExPack Valheim** 5.4.2333 або новіше
- **Jotunn (JVL)** 2.30.3 або новіше
- .NET SDK для збірки (ціль `net48`)

## Збірка

1. Шляхи до гри та профілю r2modman записані в `src/MeadMastery.csproj`. Їх можна перекрити змінними середовища `VALHEIM_INSTALL` і `R2_PROFILE`.
2. `dotnet build src/MeadMastery.csproj -c Release`
3. DLL автоматично копіюється в `BepInEx/plugins/MeadMastery/` профілю.

Код не звертається до приватних членів гри напряму (тільки через Harmony і Traverse), тому публікатор збірок не потрібен: достатньо звичайних DLL з `valheim_Data/Managed`.

## Структура

```
GUIDE.md                 — інструкція та стан проєкту
SPEC.md                  — специфікація функціоналу
src/
  MeadMastery.csproj     — проєкт
  MeadMasteryPlugin.cs   — точка входу, конфіг, навичка, локалізація
  MeadRegistry.cs        — реєстр медовух + публічний API
  Items.cs               — нові предмети (основи загущення/розбавлення)
  StarMath.cs            — формула шансів зірок, без залежностей від гри
  StarRoller.cs          — кидок зірок за конфігом і масштабування ефектів
  Patches.cs             — Harmony-патчі (ферментер, крафт, вживання, тултіпи)
  Barrels.cs             — бочки загущення/розбавлення (piece + логіка)
  ModelStats.cs          — діагностика: статистика ванільних моделей у журнал
```

## API для інших модів

```csharp
MeadMastery.API.RegisterMead("MyCustomMead");
MeadMastery.API.UnregisterMead("SomePrefab");
bool ok = MeadMastery.API.IsMead("MeadHealthMinor");
```
