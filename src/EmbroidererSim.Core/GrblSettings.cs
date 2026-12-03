namespace EmbroidererSim.Core;

public sealed record GrblSetting(int Id, string Name, string Group, string Help, bool ReadOnly = false);

public static class GrblSettings
{
    public static IReadOnlyList<GrblSetting> All { get; } = Create();
    private static List<GrblSetting> Create()
    {
        var result = new List<GrblSetting>();
        void Add(int id, string name, string help, bool readOnly = false) => result.Add(new(id, name, id is >= 33 and <= 41 ? "Вышивка" : "GRBL", help, readOnly));
        Add(0,"Импульс STEP, мкс","Целое, 3–255 мкс"); Add(1,"Отключение шаговых, мс","0–255; 255 удерживает двигатели");
        Add(2,"Инверсия STEP, маска","Биты X=1, Y=2; целое 0–15"); Add(3,"Инверсия DIR, маска","Биты X=1, Y=2; целое 0–15");
        Add(4,"Инверсия ENABLE","0 или 1; после изменения выполните сброс"); Add(5,"Инверсия концевиков","0 или 1; после изменения выполните сброс");
        Add(6,"Инверсия датчика иглы","0 или 1; P в статусе соответствует игле в ткани");
        Add(7,"Resume PROBE (совм.)","В вышивателе разрешено только 0",true);Add(8,"PWM (совместимость)","Только 50; нейтраль задаёт $34",true);
        Add(10,"Маска отчёта статуса","Целое 0–255");Add(11,"Junction deviation, мм","Допуск планировщика; число не меньше 0");
        Add(12,"Допуск дуг, мм","Унаследован; дуги в вышивателе запрещены");Add(13,"Отчёт в дюймах","0 или 1; экран SIM всегда показывает мм");
        Add(20,"Программные лимиты","0 или 1; для включения нужен $22=1");Add(21,"Аппаратные концевики","0 или 1");Add(22,"Поиск нуля","0 или 1");
        Add(23,"Направление homing","Маска 0–15");Add(24,"Подача homing, мм/мин","Больше 0");Add(25,"Поиск homing, мм/мин","Больше 0");
        Add(26,"Дребезг homing, мс","Целое 0–255");Add(27,"Отход homing, мм","Больше 0");
        Add(30,"Максимум S (GRBL)","Унаследован; не задаёт PWM-профиль вышивателя");Add(31,"Минимум S (GRBL)","Унаследован; не задаёт PWM-профиль вышивателя");
        Add(32,"Лазерный режим","В вышивателе разрешено только 0",true);
        Add(33,"Обрезка, % PWM","0 ≤ $33 < $34 < $35 ≤ $36 ≤ 100");Add(34,"Нейтраль, % PWM","0 ≤ $33 < $34 < $35 ≤ $36 ≤ 100");
        Add(35,"Длинный стежок, %","Скорость auto от 8 мм; резервный старт manual");Add(36,"Короткий стежок, %","Скорость auto до 2 мм; верхняя граница рабочего PWM");
        Add(37,"Старт, % (0 = $35)","0 либо выше $34 и не выше $36");Add(38,"Автозапуск, 0/1","Автоматически включать привод перед G1");
        Add(39,"Обрезка G0, мм","0 отключает; длины последовательных G0 суммируются");Add(40,"Хвостик, 0–10 ст.","0 отключает паузу для обрезки хвостика");Add(41,"Монохром, 0/1","1 игнорирует смену нити M6");
        foreach (var (start, name, unit) in new[] { (100,"Шаги", "шаг/мм"), (110,"Скорость", "мм/мин"), (120,"Ускорение", "мм/с²"), (130,"Ход", "мм") })
            for (var axis = 0; axis < 4; axis++)
            {
                var letter = "XYZA"[axis];
                result.Add(new(start+axis,$"{name} {letter}, {unit}",axis<2 ? "Оси X/Y" : "GRBL",axis<2 ? "Значение больше 0. Менять до запуска программы." : "Унаследованная ось; Z/A в вышивателе не используются",axis>=2));
            }
        return result;
    }

    public static void Validate(int id, double value)
    {
        var setting = All.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException("Неизвестная настройка");
        if (setting.ReadOnly) throw new ArgumentException($"${id}: параметр доступен только для чтения");
        if (!double.IsFinite(value) || value < 0) throw new ArgumentException($"${id}: нужно конечное неотрицательное число");
        if ((id >= 100 || id is 24 or 25 or 27) && value <= 0) throw new ArgumentException($"${id}: значение должно быть больше нуля");
        if (id is 0 or 1 or 2 or 3 or 4 or 5 or 6 or 10 or 13 or 20 or 21 or 22 or 23 or 26 or 38 or 40 or 41)
        {
            var maximum = id is 4 or 5 or 6 or 13 or 20 or 21 or 22 or 38 or 41 ? 1 : id is 2 or 3 or 23 ? 15 : id == 40 ? 10 : 255;
            if (value != Math.Floor(value) || value > maximum || id == 0 && value < 3) throw new ArgumentException($"${id}: недопустимое целое значение");
        }
        if (id is >= 33 and <= 37 && value > 100 || id == 39 && value > 100000) throw new ArgumentException($"${id}: значение вне диапазона");
    }
}
