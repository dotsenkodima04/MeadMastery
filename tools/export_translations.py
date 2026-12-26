"""Збирає TRANSLATIONS.md — таблицю всіх текстів мода чотирма мовами для вичитки.
Джерело — src/Localization.cs, тож таблиця завжди відповідає тому, що в грі.

    python -I tools/export_translations.py
"""
import io, os, re, sys

sys.stdout.reconfigure(encoding="utf-8")
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
text = io.open(os.path.join(root, "src", "Localization.cs"), encoding="utf-8").read()

order = ["English", "Ukrainian", "Russian", "Polish"]
titles = {"English": "English", "Ukrainian": "Українська", "Russian": "Русский", "Polish": "Polski"}
langs = {}
for m in re.finditer(r'AddTranslation\("(\w+)", new Dictionary<string, string>\s*\{(.*?)\n            \}\);', text, re.S):
    langs[m.group(1)] = {k: v.replace('\\"', '"') for k, v in re.findall(r'\{ "(mm_[a-z_]+)", "((?:[^"\\]|\\.)*)" \}', m.group(2))}

KEY = "[<color=yellow><b>$KEY_Use</b></color>]"

# (ключ, де це видно в грі)
sections = [
    ("Назви", "Те, що гравець бачить у меню будівництва, у списку навичок і в інвентарі.", [
        ("mm_skill_fermenting", "Назва навички у списку навичок"),
        ("mm_barrel_thickener", "Назва станції загущення: меню молотка, підказка при наведенні"),
        ("mm_barrel_diluter", "Назва станції розбавлення: меню молотка, підказка при наведенні"),
        ("mm_item_thickenerbase", "Назва предмета: основа для станції загущення"),
        ("mm_item_diluterbase", "Назва предмета: основа для станції розбавлення"),
    ]),
    ("Описи", "Довгі тексти під назвою: у меню молотка, у списку навичок, у підказці предмета.", [
        ("mm_skill_fermenting_desc", "Опис навички"),
        ("mm_barrel_thickener_desc", "Опис станції загущення в меню молотка"),
        ("mm_barrel_diluter_desc", "Опис станції розбавлення в меню молотка"),
        ("mm_item_thickenerbase_desc", "Опис основи загущення в підказці предмета"),
        ("mm_item_diluterbase_desc", "Опис основи розбавлення в підказці предмета"),
    ]),
    ("Підказка при наведенні на станцію", "Рядки під назвою станції. Частина з них складається з кількох слів, приклади нижче.", [
        ("mm_barrel_empty", "Станція порожня, і в гравця немає чого покласти"),
        ("mm_barrel_load", "Дія на клавіші E. Після слова йде двокрапка й назва напою: «[E] Додати: Смачна медовиця ★★ x3 + Основа»"),
        ("mm_barrel_base", "Слово «основа» всередині рядків: «+ Основа», «Основа 0/1»"),
        ("mm_barrel_no_base", "У дужках після напою, коли основи немає: «(серед речей немає основи)»"),
        ("mm_barrel_other_kind", "Перемикання на інший напій: «[Shift + E] Інша медовиця (2/3)»"),
        ("mm_barrel_needs", "Частково завантажена станція: «Завантажено: Смачна медовиця 2/3, Основа 0/1»"),
        ("mm_barrel_processing", "Станція працює: «Обробка: 45%»"),
        ("mm_barrel_ready", "Готово, можна забирати. Разом із наступним рядком: «Готово! [E] Забрати»"),
        ("mm_barrel_collect", "Дія на клавіші E, коли готово: «Готово! [E] Забрати»"),
    ]),
    ("Повідомлення", "Короткі написи посеред екрана у відповідь на дію гравця.", [
        ("mm_barrel_selected", "Після перемикання напою: «Вибрано: Смачна медовиця ★★ (2/3)»"),
        ("mm_barrel_nothing", "Натиснули E, а покласти нічого"),
        ("mm_barrel_need_same", "Є напій, але замало однакових. Після тексту в дужках потрібна кількість: «… (3)»"),
        ("mm_barrel_wrong_quality", "Напій такої якості ця станція не бере (1★ у розбавлення, 5★ у загущення)"),
        ("mm_barrel_mismatch", "У станції вже лежить інший напій"),
        ("mm_barrel_busy", "Станція ще працює, а гравець пробує щось покласти"),
        ("mm_barrel_full", "Цього предмета вже покладено достатньо"),
    ]),
]

def cell(s):
    s = s.replace(KEY, "[E]")
    return s.replace("|", "\\|")

out = ["# Тексти MeadMastery чотирма мовами", "",
       "Файл зібрано автоматично з `src/Localization.cs` командою `python -I tools/export_translations.py`. "
       "Правити треба `src/Localization.cs`, а цей файл після правок перезібрати.", "",
       "Терміни взято з таблиці локалізації самої гри (Valheim 1.0.32):", "",
       "| Поняття | English | Українська | Русский | Polski |", "|---|---|---|---|---|",
       "| Медовуха | Mead | медовиця | медовуха | miód pitny |",
       "| Бочка бродіння | Fermenter | Бродильна бочка | Бродильная бочка | Kadź fermentacyjna |",
       "| Котел для медовух | Mead Ketill | Казан для медовиці | Котел для медовух | Czara Miodna |",
       "| Якість предмета | Quality | Якість | Качество | Jakość |",
       "| Інвентар | Inventory | Речі | Инвентарь | Ekwipunek |",
       "| Навички (для порівняння) | Cooking, Farming | Кухарство, Фермерство | Кулинария, Земледелие | Gotowanie, Rolnictwo |",
       ""]
seen = set()
for title, intro, rows in sections:
    out += [f"## {title}", "", intro, "", "| Де це в грі | " + " | ".join(titles[l] for l in order) + " |", "|---|---|---|---|---|"]
    for key, where in rows:
        seen.add(key)
        out.append(f"| {where} | " + " | ".join(cell(langs[l][key]) for l in order) + " |")
    out.append("")

missing = sorted(set(langs["English"]) - seen)
if missing:
    sys.exit(f"у таблиці немає ключів: {missing}")

out += ["## Тексти, які мод бере з самої гри", "",
        "Їх перекладати не треба: це рядки Valheim, і вони є всіма мовами гри.", "",
        "| Де це в грі | English | Українська | Русский | Polski |", "|---|---|---|---|---|",
        "| Предмет покладено в станцію: «Додано: Смачна медовиця (1/3)» | Added | Додано: | Добавлено | Dodano |",
        "| У станцію пробують покласти не той предмет | Wrong item | Хибний предмет | Неподходящий предмет | Niewłaściwy przedmiot |",
        "| Над станцією немає даху | Requires a roof | Потрібен дах | Требуется крыша | Wymaga dachu |",
        "| Станція стоїть без стін | Too exposed | потрібні стіни | Вне укрытия | Zbyt odkryty |",
        "| Станція в чужій захищеній зоні | No access | Немає доступу | Нет доступа | Brak dostępu |",
        ""]
io.open(os.path.join(root, "TRANSLATIONS.md"), "w", encoding="utf-8", newline="\n").write("\n".join(out))
print(f"TRANSLATIONS.md: {sum(len(r) for _, _, r in sections)} рядків мода, мови: {', '.join(order)}")
