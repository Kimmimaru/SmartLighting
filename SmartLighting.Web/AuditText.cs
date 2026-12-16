using System.Text.Json;

namespace SmartLighting.Web;

// Лише форматування для екрана. Журнал і підписані знімки не змінюються.
public static class AuditText
{
    private static readonly Dictionary<string,string> Labels=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Administrator"]="Адміністратор",
        ["Dispatcher"]="Диспетчер",
        ["Technician"]="Технік",
        ["User"]="Користувач",
        ["System"]="Система",
        ["Unauthenticated"]="Без входу",
        ["Confirmed"]="Підтверджено пристроєм",
        ["Fallback"]="Резервний",
        ["LUX"]="Освітленість",
        ["POWER"]="Потужність (архівний датчик)",
        ["PowerSensorArchived"]="Архівування датчика потужності",
        ["Anonymous"]="Анонімний користувач",
        ["Resource"]="Ресурс",
        ["Database"]="База даних",
        ["ControlOperation"]="Операція керування",
        ["Incident"]="Подія",
        ["IncidentAssignment"]="Завдання",
        ["MaintenanceRecord"]="Робота",
        ["LuminaireAssignment"]="Конфігурація світильника",
        ["SensorAssignment"]="Прив’язка датчика",
        ["Notification"]="Сповіщення",
        ["Employee"]="Працівник",
        ["Device"]="Пристрій",
        ["Controller"]="Контролер",
        ["Luminaire"]="Світильник",
        ["Sensor"]="Датчик",
        ["City"]="Місто",
        ["Street"]="Вулиця",
        ["Zone"]="Ділянка",
        ["Group"]="Група",
        ["LightingGroup"]="Група освітлення",
        ["SetManual"]="Встановлення ручного режиму",
        ["CancelManual"]="Скасування ручного режиму",
        ["AccessDenied"]="Відмова в доступі",
        ["PermanentlyDeleted"]="Остаточне видалення",
        ["CascadeDeactivated"]="Деактивація об’єктів",
        ["CascadeRestored"]="Відновлення об’єктів",
        ["DemoSeed"]="Підготовка демонстраційних даних",
        ["Login"]="Вхід у систему",
        ["LoginFailed"]="Невдалий вхід",
        ["LoginLockedOut"]="Блокування входу",
        ["Logout"]="Вихід із системи",
        ["IncidentAcknowledged"]="Підтвердження події",
        ["IncidentAssigned"]="Призначення техніка",
        ["IncidentReassigned"]="Перепризначення техніка",
        ["AssignmentCancelled"]="Скасування призначення",
        ["IncidentAssignmentCancelled"]="Скасування завдання",
        ["AssignmentMailRetried"]="Архівна дія щодо завдання техніка",
        ["NotificationRetried"]="Архівна дія щодо події диспетчера",
        ["RepairReported"]="Подання звіту про ремонт",
        ["RolesChanged"]="Зміна ролей",
        ["KyivDemoLocationChanged"]="Уточнення координат у Києві",
        ["LuminaireAssigned"]="Прив’язка світильника",
        ["LuminaireConfigurationChanged"]="Зміна конфігурації",
        ["LuminaireConfigurationClosed"]="Закриття конфігурації",
        ["LuminaireConfigurationReopened"]="Нова конфігурація",
        ["MaintenanceRecorded"]="Реєстрація роботи",
        ["MaintenanceUpdated"]="Виправлення запису роботи",
        ["MaintenanceCorrected"]="Виправлення запису роботи",
        ["SensorAssigned"]="Прив’язка датчика",
        ["SensorDetached"]="Від’єднання датчика",
        ["SensorReassigned"]="Переприв’язка датчика",
        ["HistoryNameRecorded"]="Перша фіксація назви або імені",
        ["LightingProfile"]="Профіль освітлення",
        ["SimulatorMonitoringStarted"]="Початок нагляду після успішного обміну",
        ["SimulatorKeyIssued"]="Видача ключа контролера",
        ["SimulatorRevoked"]="Відкликання ключа контролера",
        ["Timeout"]="Час вичерпано",
        ["Healthy"]="Справний",
        ["Fault"]="Несправність",
        ["Stale"]="Застарілі",
        ["SimulatorKeyRevoked"]="Відкликання ключа контролера",
        ["ControllerReplaced"]="Заміна контролера",
        ["LuminaireReplaced"]="Заміна світильника",
        ["SensorReplaced"]="Заміна датчика",
        ["Automatic"]="Автоматичний",
        ["Manual"]="Ручний",
        ["Simulated"]="Змодельовані",
        ["Valid"]="Достовірні",
        ["Complete"]="Повні",
        ["Partial"]="Часткові",
        ["Pending"]="Очікує виконання",
        ["Cancelled"]="Скасовано",
        ["Executed"]="Виконано",
        ["Applied"]="Застосовано",
        ["Acknowledged"]="Підтверджено",
        ["Superseded"]="Замінено",
        ["Rejected"]="Відхилено",
        ["Expired"]="Строк минув",
        ["TimedOut"]="Час вичерпано",
        ["Unknown"]="Невідомо",
        ["Failed"]="Помилка",
        ["Invalid"]="Некоректні дані",
        ["Accepted"]="Прийнято",
        ["Success"]="Успішно",
        ["Failure"]="Помилка",
        ["Denied"]="Відмовлено",
        ["Motion"]="Рух",
        ["Illuminance"]="Освітленість",
        ["Light"]="Освітленість",
    };
    static AuditText()
    {
        foreach(var (key,name) in new[]{("Employee","працівника"),("Device","пристрою"),("Territory","території")})
            foreach(var (action,label) in new[]{("Created","Створення"),("Updated","Редагування"),
                ("Deactivated","Деактивація"),("Activated","Активація")})
                Labels[key+action]=label+" "+name;
    }
    public static string Title(string? code)=>string.IsNullOrWhiteSpace(code)?"—":
        Labels.GetValueOrDefault(code,"Невідомо");
    public static string[] Matches(string text)=>Labels.Where(x=>x.Value.Contains(text,StringComparison.OrdinalIgnoreCase))
        .Select(x=>x.Key).ToArray();
    private static readonly TimeZoneInfo Zone=TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
    public static string Time(DateTime utc)=>TimeZoneInfo.ConvertTime(
        new DateTimeOffset(DateTime.SpecifyKind(utc,DateTimeKind.Utc)),Zone).ToString("dd.MM.yyyy HH:mm:ss zzz");
    private static readonly Dictionary<string,string> Fields=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Id"]="Номер",
        ["DeviceId"]="Пристрій",
        ["DeviceCode"]="Код",
        ["Code"]="Код",
        ["Name"]="Назва",
        ["Role"]="Роль",
        ["Roles"]="Ролі",
        ["IsActive"]="Активність",
        ["Active"]="Активність",
        ["IsSimulated"]="Віртуальний",
        ["RegisteredAt"]="Реєстрація",
        ["DeactivatedAt"]="Деактивація",
        ["From"]="Початок",
        ["To"]="Завершення",
        ["ValidFrom"]="Початок",
        ["ValidTo"]="Завершення",
        ["Boundary"]="Час зміни",
        ["CreatedAt"]="Час створення",
        ["PerformedAt"]="Виконано",
        ["AssignmentId"]="Прив’язка",
        ["SensorAssignmentId"]="Прив’язка датчика",
        ["MaintenanceId"]="Робота",
        ["IncidentId"]="Подія",
        ["OperationId"]="Операція",
        ["ControllerId"]="Контролер",
        ["LuminaireId"]="Світильник",
        ["SensorId"]="Датчик",
        ["SensorTypeId"]="Тип датчика",
        ["MinValue"]="Мінімум",
        ["MaxValue"]="Максимум",
        ["SamplingIntervalSeconds"]="Інтервал, с",
        ["GroupId"]="Група",
        ["ZoneId"]="Ділянка",
        ["StreetId"]="Вулиця",
        ["CityId"]="Місто",
        ["ProfileId"]="Профіль",
        ["SourceId"]="Попередня операція",
        ["Latitude"]="Широта",
        ["Longitude"]="Довгота",
        ["LocationSource"]="Джерело координат",
        ["Brightness"]="Яскравість, %",
        ["RequestedBrightness"]="Запитана яскравість, %",
        ["ExpiresAt"]="Діє до",
        ["TargetBrightness"]="Цільова яскравість, %",
        ["Minutes"]="Тривалість, хв",
        ["DurationMinutes"]="Тривалість, хв",
        ["Count"]="Кількість",
        ["RatedPowerW"]="Потужність, Вт",
        ["Power"]="Потужність, Вт",
        ["Status"]="Стан",
        ["Items"]="Об’єкти",
        ["AffectedOperations"]="Відновлення недоступне за операціями",
        ["Deleted"]="Видалено",
        ["Kind"]="Тип",
        ["Root"]="Вибрано",
        ["Key"]="Об’єкт",
        ["Changes"]="Зміни",
        ["After"]="Стало",
        ["Before"]="Було",
        ["OldDevice"]="Попередній пристрій",
        ["NewDevice"]="Новий пристрій",
        ["Lamps"]="Світильники",
        ["Sensors"]="Датчики",
        ["Counts"]="Кількості",
        ["Mode"]="Режим",
    };
    public static string Describe(string? json)
    {
        if(string.IsNullOrWhiteSpace(json)) return "—";
        try
        {
            using var doc=JsonDocument.Parse(json);
            int budget=300;
            string Format(JsonElement node,string field="",int depth=0)
            {
                if(depth>10 || --budget<0) return "…";
                switch(node.ValueKind)
                {
                    case JsonValueKind.True: return "так";
                    case JsonValueKind.False: return "ні";
                    case JsonValueKind.Null: return "—";
                    case JsonValueKind.Number: return node.GetRawText();
                    case JsonValueKind.String:
                        if(node.TryGetDateTimeOffset(out var dt) && (node.GetString()!.EndsWith('Z') ||
                            node.GetString()!.Length>=6 && node.GetString()![^6] is '+' or '-')) return Time(dt.UtcDateTime);
                        if(node.TryGetDateTime(out var t)) return Time(t);
                        if(field is "Name" or "Code" or "DeviceCode" or "Id") return node.GetString()??"—";
                        return Title(node.GetString());
                    case JsonValueKind.Array:
                        var rows=new List<string>();
                        foreach(var x in node.EnumerateArray())
                        {
                            if(budget<=0){rows.Add("…");break;}
                            rows.Add(Format(x,field,depth+1));
                        }
                        return string.Join(" · ",rows);
                    case JsonValueKind.Object:
                        var lines=new List<string>();
                        foreach(var pair in node.EnumerateObject())
                        {
                            if(budget<=0){lines.Add("…");break;}
                            if(!Fields.TryGetValue(pair.Name,out var label))
                            {
                                if(field!="Counts" || !Labels.TryGetValue(pair.Name,out label)) continue;
                            }
                            if(pair.Name=="Key" && pair.Value.ValueKind!=JsonValueKind.Object) continue;
                            lines.Add(label+" — "+Format(pair.Value,pair.Name,depth+1));
                        }
                        return string.Join(depth==0?"\n":", ",lines);
                    default:return "—";
                }
            }
            var result=Format(doc.RootElement);
            return string.IsNullOrWhiteSpace(result)?"Немає відкритих полів":result;
        }
        catch(JsonException){return "Формат запису не розпізнано";}
    }
}
