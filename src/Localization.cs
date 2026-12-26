using System.Collections.Generic;
using Jotunn.Entities;
using Jotunn.Managers;

namespace MeadMastery
{
    /// <summary>
    /// Тексти мода чотирма мовами: англійська, українська, російська, польська.
    ///
    /// Терміни звірено з текстами самої гри (таблиця локалізації Valheim 1.0.32) для кожної мови:
    ///   медовуха          — Mead / медовиця / медовуха / miód pitny
    ///   бочка бродіння    — Fermenter / Бродильна бочка / Бродильная бочка / Kadź fermentacyjna
    ///   якість предмета   — Quality / Якість / Качество / Jakość
    ///   інвентар          — Inventory / Речі / Инвентарь / Ekwipunek
    ///   «готово», «забрати», «порожньо», «додати» — як у ванільних плавильні, вулика й бочки бродіння.
    /// Повідомлення, які в грі вже є слово в слово, беруться прямо з неї ($msg_added, $msg_wrongitem,
    /// $piece_fermenter_needroof, $piece_fermenter_exposed) і тому перекладені всіма мовами гри.
    /// У самих перекладах не має бути токенів ($KEY_Use, $item_...): гра розгортає токени лише в тексті,
    /// який їй передали, а всередину підставленого перекладу вже не заглядає — клавіша лишилась би
    /// написом «$KEY_Use». Тому рядки з клавішею складаються в коді з окремих слів.
    /// Мови, яких тут немає, отримують англійський текст. Переклад можна додати й без зміни мода:
    /// Jotunn сам читає файли Translations/&lt;Мова&gt;/*.json із теки плагіна.
    /// </summary>
    internal static class ModLocalization
    {
        public static void Register()
        {
            CustomLocalization loc = LocalizationManager.Instance.GetLocalization();
            loc.AddTranslation("English", new Dictionary<string, string>
            {
                { "mm_skill_fermenting", "Fermenting" },
                { "mm_skill_fermenting_desc", "Chance for higher quality meads from the fermenter." },
                { "mm_barrel_thickener", "Evaporator" },
                { "mm_barrel_thickener_desc", "Boils several identical meads down into one of higher quality." },
                { "mm_barrel_diluter", "Bottling Cask" },
                { "mm_barrel_diluter_desc", "Thins a mead of high quality into several weaker ones." },
                { "mm_item_thickenerbase", "Thickening Base" },
                { "mm_item_thickenerbase_desc", "A honey infusion with meadow herbs. Needed to thicken meads in the evaporator." },
                { "mm_item_diluterbase", "Dilution Base" },
                { "mm_item_diluterbase_desc", "A light syrup of berries and honey. Needed to dilute meads in the bottling cask." },
                { "mm_barrel_empty", "Empty. Needs meads and a base." },
                { "mm_barrel_load", "Add" },
                { "mm_barrel_base", "Base" },
                { "mm_barrel_nothing", "Nothing suitable in inventory" },
                { "mm_barrel_need_same", "Not enough identical meads of the same quality" },
                { "mm_barrel_other_kind", "Other mead" },
                { "mm_barrel_no_base", "no base in inventory" },
                { "mm_barrel_selected", "Selected" },
                { "mm_barrel_ready", "Done!" },
                { "mm_barrel_collect", "Collect" },
                { "mm_barrel_processing", "Processing" },
                { "mm_barrel_needs", "Loaded" },
                { "mm_barrel_wrong_quality", "This quality can't be used here" },
                { "mm_barrel_mismatch", "It already holds a different mead" },
                { "mm_barrel_busy", "Still working" },
                { "mm_barrel_full", "No more of that is needed" }
            });

            loc.AddTranslation("Ukrainian", new Dictionary<string, string>
            {
                { "mm_skill_fermenting", "Бродіння" },
                { "mm_skill_fermenting_desc", "Імовірність вищої якості медовиці з бродильної бочки." },
                { "mm_barrel_thickener", "Випарник" },
                { "mm_barrel_thickener_desc", "Виварює кілька однакових медовиць в одну вищої якості." },
                { "mm_barrel_diluter", "Розливна" },
                { "mm_barrel_diluter_desc", "Розбавляє медовицю високої якості на кілька слабших." },
                { "mm_item_thickenerbase", "Основа загущення" },
                { "mm_item_thickenerbase_desc", "Медовий настій на лугових травах. Потрібен, щоб загущувати медовицю у випарнику." },
                { "mm_item_diluterbase", "Основа розбавлення" },
                { "mm_item_diluterbase_desc", "Легкий ягідно-медовий сироп. Потрібен, щоб розбавляти медовицю в розливній." },
                { "mm_barrel_empty", "Порожньо. Потрібні медовиці й основа." },
                { "mm_barrel_load", "Додати" },
                { "mm_barrel_base", "Основа" },
                { "mm_barrel_nothing", "Серед речей немає нічого підхожого" },
                { "mm_barrel_need_same", "Бракує однакових медовиць однієї якості" },
                { "mm_barrel_other_kind", "Інша медовиця" },
                { "mm_barrel_no_base", "серед речей немає основи" },
                { "mm_barrel_selected", "Вибрано" },
                { "mm_barrel_ready", "Готово!" },
                { "mm_barrel_collect", "Забрати" },
                { "mm_barrel_processing", "Обробка" },
                { "mm_barrel_needs", "Завантажено" },
                { "mm_barrel_wrong_quality", "Ця якість сюди не підходить" },
                { "mm_barrel_mismatch", "Тут уже інша медовиця" },
                { "mm_barrel_busy", "Ще працює" },
                { "mm_barrel_full", "Цього більше не потрібно" }
            });

            loc.AddTranslation("Russian", new Dictionary<string, string>
            {
                { "mm_skill_fermenting", "Брожение" },
                { "mm_skill_fermenting_desc", "Шанс получить медовуху более высокого качества из бродильной бочки." },
                { "mm_barrel_thickener", "Выпарник" },
                { "mm_barrel_thickener_desc", "Вываривает несколько одинаковых медовух в одну более высокого качества." },
                { "mm_barrel_diluter", "Разливная бочка" },
                { "mm_barrel_diluter_desc", "Разбавляет медовуху высокого качества на несколько более слабых." },
                { "mm_item_thickenerbase", "Основа сгущения" },
                { "mm_item_thickenerbase_desc", "Медовый настой на луговых травах. Нужен, чтобы сгущать медовуху в выпарнике." },
                { "mm_item_diluterbase", "Основа разбавления" },
                { "mm_item_diluterbase_desc", "Легкий ягодно-медовый сироп. Нужен, чтобы разбавлять медовуху в разливной бочке." },
                { "mm_barrel_empty", "Пусто. Нужны медовухи и основа." },
                { "mm_barrel_load", "Добавить" },
                { "mm_barrel_base", "Основа" },
                { "mm_barrel_nothing", "В инвентаре нет ничего подходящего" },
                { "mm_barrel_need_same", "Не хватает одинаковых медовух одного качества" },
                { "mm_barrel_other_kind", "Другая медовуха" },
                { "mm_barrel_no_base", "в инвентаре нет основы" },
                { "mm_barrel_selected", "Выбрано" },
                { "mm_barrel_ready", "Готово!" },
                { "mm_barrel_collect", "Забрать" },
                { "mm_barrel_processing", "Обработка" },
                { "mm_barrel_needs", "Загружено" },
                { "mm_barrel_wrong_quality", "Это качество сюда не подходит" },
                { "mm_barrel_mismatch", "Здесь уже другая медовуха" },
                { "mm_barrel_busy", "Еще работает" },
                { "mm_barrel_full", "Этого больше не нужно" }
            });

            loc.AddTranslation("Polish", new Dictionary<string, string>
            {
                { "mm_skill_fermenting", "Fermentacja" },
                { "mm_skill_fermenting_desc", "Szansa na miód pitny wyższej jakości z kadzi fermentacyjnej." },
                { "mm_barrel_thickener", "Wyparka" },
                { "mm_barrel_thickener_desc", "Odparowuje kilka takich samych miodów pitnych w jeden wyższej jakości." },
                { "mm_barrel_diluter", "Rozlewnia" },
                { "mm_barrel_diluter_desc", "Rozcieńcza miód pitny wysokiej jakości na kilka słabszych." },
                { "mm_item_thickenerbase", "Baza zagęszczająca" },
                { "mm_item_thickenerbase_desc", "Miodowy napar z łąkowych ziół. Potrzebny do zagęszczania miodu pitnego w wyparce." },
                { "mm_item_diluterbase", "Baza rozcieńczająca" },
                { "mm_item_diluterbase_desc", "Lekki syrop z jagód i miodu. Potrzebny do rozcieńczania miodu pitnego w rozlewni." },
                { "mm_barrel_empty", "Pusta. Potrzebne miody pitne i baza." },
                { "mm_barrel_load", "Dodaj" },
                { "mm_barrel_base", "Baza" },
                { "mm_barrel_nothing", "Brak odpowiednich przedmiotów w ekwipunku" },
                { "mm_barrel_need_same", "Za mało takich samych miodów pitnych tej samej jakości" },
                { "mm_barrel_other_kind", "Inny miód pitny" },
                { "mm_barrel_no_base", "brak bazy w ekwipunku" },
                { "mm_barrel_selected", "Wybrano" },
                { "mm_barrel_ready", "Gotowe!" },
                { "mm_barrel_collect", "Wyjmij" },
                { "mm_barrel_processing", "Przetwarzanie" },
                { "mm_barrel_needs", "Załadowano" },
                { "mm_barrel_wrong_quality", "Ta jakość tutaj nie pasuje" },
                { "mm_barrel_mismatch", "Tu jest już inny miód pitny" },
                { "mm_barrel_busy", "Jeszcze pracuje" },
                { "mm_barrel_full", "Więcej tego nie potrzeba" }
            });
        }
    }
}
