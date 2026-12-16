using Frame = SmartLighting.Application.Lighting.Frame;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SmartLighting.Application.Lighting;

namespace SmartLighting.Simulator;

public partial class MainWindow : Window
{
    private sealed class Lamp(LampInfo info)
    {
        public LampInfo Info { get; } = info;
        public Memory Memory = new();
        public bool Fault, Broken, Pulse, SendMotion;
        public decimal Actual;
        public string Mode = "Automatic";
        public long Version;
        public long? Ack;
        public DateTime Until;
        public double X;
    }

    private sealed class Actor(bool car)
    {
        public bool Car { get; } = car;
        public double X = car ? -65 : 1090;
    }

    private readonly List<Actor> traffic = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Stopwatch time = Stopwatch.StartNew();
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(4) };
    private List<Lamp> lamps = [], visible = [];
    private string? endpoint;
    private int? connectedId;
    private string secret = "";
    private bool busy, loading;
    private int generation;
    private double previous, nextFrame, lastContact;
    private string lastError = "";
    private bool previouslyOffline;
    private Lamp? Selected => Selection.SelectedIndex >= 0 && Selection.SelectedIndex < visible.Count ?
        visible[Selection.SelectedIndex] : null;
    private int Minute => (int)Hour.Value;
    private decimal Lux => OverrideLux.IsChecked == true ? (decimal)LuxInput.Value : Adaptive.LuxAt(Minute/60d);

    public MainWindow()
    {
        InitializeComponent();
        Local();
        timer.Tick += (_,_)=>Tick();
        timer.Start();
        Closed += (_,_)=> { timer.Stop(); generation++; http.Dispose(); };
    }

    private void Note(string line)
    {
        Log.Items.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"   "+line);
        while (Log.Items.Count > 70) Log.Items.RemoveAt(70);
    }

    private void Local()
    {
        generation++; endpoint = null; connectedId = null; secret = ""; Key.Clear();
        LoadScene(Enumerable.Range(1,7).Select(i=>new LampInfo(i,i,$"DEMO-{i:00}",
            "Віртуальна вулиця",null,Profile.Demo)).ToArray());
        Connection.Text = "Автономна симуляція · без запису до БД";
        Note("Ніч. Запустіть автомобіль або пішохода й простежте за ліхтарями.");
    }

    private async void Connect(object sender,RoutedEventArgs e)
    {
        if (busy || loading) { Note("Зачекайте на завершення обміну."); return; }
        if (!int.TryParse(Number.Text,out int id) || id <= 0 || Key.Password.Trim().Length != 64 ||
            !Uri.TryCreate(Url.Text.Trim(),UriKind.Absolute,out var url) || url.Scheme != "https" ||
            !url.IsLoopback || url.UserInfo.Length != 0)
        { Note("Потрібні локальна HTTPS-адреса, номер і ключ контролера."); return; }
        loading = true;
        int epoch = ++generation;
        try
        {
            string target = url.GetLeftPart(UriPartial.Authority)+"/api/simulator/"+id;
            string key = Key.Password.Trim();
            using var req = new HttpRequestMessage(HttpMethod.Get,target+"/configuration");
            req.Headers.Add("X-Controller-Key",key);
            using var response = await http.SendAsync(req);
            if (epoch != generation) return;
            if (!response.IsSuccessStatusCode) { Note($"Підключення відхилено. HTTP {(int)response.StatusCode}."); return; }
            var config = await response.Content.ReadFromJsonAsync<LampInfo[]>();
            if (epoch != generation) return;
            if (config == null || config.Length == 0) { Note("Немає доступних віртуальних світильників."); return; }
            endpoint = target; secret = key; connectedId = id;
            LoadScene(config);
            lastContact = time.Elapsed.TotalSeconds; nextFrame = 0;
            Connection.Text = $"№{id} · конфігурацію отримано · очікуємо обмін";
            Note($"Завантажено світильників — {config.Length}. Джерело — контролер №{id}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        { Note("Не вдалося завантажити конфігурацію. Перевірте адресу й сертифікат."); }
        finally
        {
            loading = false;
            if (epoch == generation && connectedId != id && connectedId.HasValue)
                Note($"Перемикання не відбулося. Залишається контролер №{connectedId}.");
        }
    }

    private void LoadScene(LampInfo[] config)
    {
        Offline.IsChecked = false;
        previouslyOffline = false;
        var now = DateTime.UtcNow;
        var scene = TimeOnly.MinValue.AddMinutes(Minute);
        lamps = config.Select(info =>
        {
            var (state, version, until) = info.Start(now, scene, Lux);
            return new Lamp(info) { Memory = state.Memory, Actual = state.Brightness,
                Mode = state.Mode, Version = version, Until = until };
        }).ToList();
        Zones.ItemsSource = lamps.Select(x=>x.Info.Zone).Distinct().ToList();
        Zones.SelectedIndex = 0;
        ArrangeStreet();
        lastError = "";
    }

    private void ChooseZone(object sender,SelectionChangedEventArgs e) => ArrangeStreet();
    private void ArrangeStreet()
    {
        traffic.Clear();
        visible = lamps.Where(x=>x.Info.Zone == Zones.SelectedItem as string).ToList();
        for (int i=0;i<visible.Count;i++) visible[i].X = 530 + (i-(visible.Count-1)/2d)*940/Math.Max(1,visible.Count-1);
        Selection.ItemsSource = visible.Select(x=>x.Info.Code).ToList();
        Selection.SelectedIndex = visible.Count > 0 ? 0 : -1;
    }
    private void ChooseLamp(object sender,SelectionChangedEventArgs e)
    {
        if (Selected is Lamp l) { Fault.IsChecked = l.Fault; Broken.IsChecked = l.Broken; }
    }
    private void ToggleFault(object sender,RoutedEventArgs e)
    {
        if (Selected is not Lamp l) return;
        l.Fault = Fault.IsChecked == true; l.Broken = Broken.IsChecked == true;
        nextFrame = 0;
        Note(l.Info.Code+" · "+(l.Fault ? "відмова лампи" : l.Broken ? "збій датчика" : "діагностика справна"));
    }
    private void Demo(object s,RoutedEventArgs e) => Local();
    private void Day(object s,RoutedEventArgs e) { Hour.Value = 720; Cycle.IsChecked=false; OverrideLux.IsChecked=false; }
    private void Night(object s,RoutedEventArgs e) { Hour.Value = 1320; Cycle.IsChecked=false; OverrideLux.IsChecked=false; }
    private void Dusk(object s,RoutedEventArgs e) { Hour.Value = 1080; Cycle.IsChecked=false; OverrideLux.IsChecked=false; }
    private void Car(object s,RoutedEventArgs e) => traffic.Add(new(true));
    private void Walker(object s,RoutedEventArgs e) => traffic.Add(new(false));

    private void Tick()
    {
        double elapsed = time.Elapsed.TotalSeconds;
        double dt = Math.Min(.25,elapsed-previous); previous = elapsed;
        if (Cycle.IsChecked == true) Hour.Value = (Hour.Value + dt*8)%1440;
        var now = DateTime.UtcNow;
        var scene = TimeOnly.MinValue.AddMinutes(Minute);
        foreach (var actor in traffic)
        {
            double x = actor.X;
            actor.X += dt * (actor.Car ? 146 : -48);
            foreach (var l in visible)
                if (Adaptive.Crossed(x,actor.X,l.X,Math.Min(52,395d/visible.Count)))
                {
                    l.Pulse = true;
                    if (!l.SendMotion) nextFrame = Math.Min(nextFrame,elapsed+.08);
                    l.SendMotion = true;
                }
        }
        traffic.RemoveAll(v=>v.X < -80 || v.X > 1140);
        bool lost = endpoint != null && elapsed-lastContact >= 60;
        if (previouslyOffline && Offline.IsChecked != true) nextFrame = 0;
        previouslyOffline = Offline.IsChecked == true;
        foreach (var l in lamps)
        {
            var p = l.Info.Profile;
            var d = Adaptive.Evaluate(p,l.Memory,now,scene,Lux,l.Pulse,lost || l.Broken);
            l.Memory = d.Memory;
            l.Pulse = false;
            if (endpoint == null || lost || l.Broken || (l.Mode == "Manual" && now >= l.Until))
            {
                if (lost) l.Ack = null;
                Apply(l,d.Brightness,d.Mode);
            }
            if (l.Fault) Apply(l,0,l.Mode);
        }
        if (endpoint != null)
        {
            if (Offline.IsChecked == true || lost)
            {
                Connection.Text = lost ? $"№{connectedId} · автономний резервний режим" :
                    $"№{connectedId} · зв’язок призупинено · {elapsed-lastContact:0} с";
                if (Offline.IsChecked == true) foreach (var l in lamps) l.SendMotion = false;
            }
            if (!loading && !busy && Offline.IsChecked != true && elapsed >= nextFrame)
            {
                nextFrame = elapsed+.7;
                _ = Exchange(generation,endpoint,secret);
            }
        }
        Draw(scene);
    }

    private void Apply(Lamp l,decimal target,string mode)
    {
        if (l.Fault) target = 0;
        if (l.Actual == target && l.Mode == mode) return;
        l.Actual = target; l.Mode = mode;
        Note($"{l.Info.Code} · {target:0.#} % · {Mode(mode)}");
    }

    private async Task Exchange(int epoch,string address,string key)
    {
        busy = true;
        var frame = new Frame(Guid.NewGuid(),DateTime.UtcNow,Minute,Lux,lamps.Select(l=>new Reading(
            l.Info.Id,l.Info.Assignment,l.Actual,l.Mode,l.SendMotion,l.Fault,l.Broken,l.Ack,l.Version)).ToArray());
        foreach (var l in lamps) l.SendMotion = false;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post,address+"/frame") { Content=JsonContent.Create(frame) };
            req.Headers.Add("X-Controller-Key",key);
            using var response = await http.SendAsync(req);
            if (epoch != generation || Offline.IsChecked == true) return;
            if (!response.IsSuccessStatusCode)
            {
                Report($"HTTP {(int)response.StatusCode}. Перевірте ключ, час і конфігурацію. За потреби під’єднайтеся повторно.");
                return;
            }
            var reply = await response.Content.ReadFromJsonAsync<Reply>();
            if (epoch != generation || reply == null || Offline.IsChecked == true) return;
            lastContact = time.Elapsed.TotalSeconds;
            Connection.Text = $"№{connectedId} · на зв’язку · {lamps.Count} світильників · {DateTime.Now:HH:mm:ss}"; lastError="";
            foreach (var l in lamps) l.Ack = null;
            foreach (var cmd in reply.Orders)
            {
                var l = lamps.FirstOrDefault(x=>x.Info.Id == cmd.Id && x.Info.Assignment == cmd.Assignment);
                if (l == null || !cmd.AppliesTo(l.Info, l.Version, DateTime.UtcNow)) continue;
                if (cmd.Version > l.Version || cmd.Resuming)
                {
                    l.Version = cmd.Version; l.Until = cmd.Until;
                    if (!l.Broken || cmd.Mode == "Fallback") Apply(l,cmd.Brightness,cmd.Mode);
                }
                if (!cmd.Resuming) l.Ack = cmd.Command;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        { if (epoch == generation) Report("Немає відповіді сервера. Повторюємо підключення."); }
        finally { busy = false; }
    }

    private void Report(string text)
    {
        Connection.Text = $"№{connectedId} · очікування зв’язку";
        if (lastError != text) Note(text);
        lastError = text;
        nextFrame = time.Elapsed.TotalSeconds+2;
    }

    private static string Mode(string m) => m == "Manual" ? "Ручний" : m == "Fallback" ? "Резервний" : "Автоматичний";

    // Один графічний шар для вулиці. Не створюємо сотні WPF-контролів на кожному такті.
    private readonly DrawingGroup graphics = new();
    private readonly Dictionary<string,Brush> brushes = new();
    private Brush Paint(string hex)
    {
        if (brushes.TryGetValue(hex,out var brush)) return brush;
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return brushes[hex] = b;
    }

    private void Draw(TimeOnly scene)
    {
        if (Street.Children.Count == 0)
        {
            Street.Children.Add(new Image { Source = new DrawingImage(graphics), Stretch = Stretch.Fill,
                Width=1060,Height=365,IsHitTestVisible=false });
            Street.MouseLeftButtonDown += (_,args) => {
                if (visible.Count > 0) Selection.SelectedIndex = visible.IndexOf(
                    visible.MinBy(l=>Math.Abs(l.X-args.GetPosition(Street).X))!);
            };
        }
        Clock.Text = scene.ToString("HH:mm")+"   ·   "+Lux.ToString("0.#")+" лк";
        double light = Math.Clamp((double)Lux/150,0,1);
        bool day = light > .4;
        using var dc=graphics.Open();
        dc.PushClip(new RectangleGeometry(new Rect(0,0,1060,365)));
        void Box(double x,double y,double w,double h,string c,double round=0) =>
            dc.DrawRoundedRectangle(Paint(c),null,new Rect(x,y,w,h),round,round);
        void Dot(double x,double y,double size,string c) => dc.DrawEllipse(Paint(c),null,new(x,y),size,size);
        void Line(double x,double y,double x2,double y2,double width,string color) =>
            dc.DrawLine(new Pen(Paint(color),width),new(x,y),new(x2,y2));
        void Label(double x,double y,string text,string color,double size=14)
        {
            var f = new FormattedText(text,System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,new Typeface("Segoe UI Semibold"),size,Paint(color),1);
            dc.DrawText(f,new Point(x-f.Width/2,y));
        }
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb((byte)(11+100*light),(byte)(28+156*light),
            (byte)(58+170*light)),Color.FromRgb((byte)(63+161*light),(byte)(91+142*light),(byte)(132+113*light)),90),
            null,new Rect(0,0,1060,365));
        Dot(952,53,23,day ? "#FFEEA7" : "#E6F2FF");
        if (!day) for(int i=0;i<38;i++) Dot((i*293)%1060,9+(i*53)%77,1,"#E5E9FF");
        for(int i=0;i<18;i++)
        {
            int y=89+i*41%77;
            Box(i*61,y,59,222-y,day?"#8CA6B7":"#1C324C");
            for(int k=0;k<3;k++) for(int h=y+10;h<211;h+=21)
                Box(i*61+9+k*16,h,9,10,day?"#BDDBE7":(h+k)%3==0?"#DBAD60":"#29415D");
        }
        Box(0,211,1060,154,day?"#536577":"#21334A");
        Box(0,214,1060,46,day?"#B3BEBA":"#526072");
        Box(0,260,1060,5,"#CAD3D6");
        for(int j=0;j<1060;j+=52) Box(j,316,28,3,"#ACB4BD");
        for(int i=0;i<8;i++)
        {
            double x=130*i+24;
            Box(x-3,182,6,42,"#344850"); Dot(x,180,23,day?"#457F6C":"#154348");
            Dot(x-8,169,13,day?"#60A37C":"#235351");
        }
        foreach(var l in visible)
        {
            double x=l.X, k=(double)l.Actual/100;
            if (k > 0)
            {
                var beam = new RadialGradientBrush(Color.FromArgb((byte)(90+155*k),255,227,123),Colors.Transparent);
                dc.DrawEllipse(beam,null,new Point(x,223),48+38*k,78+34*k);
                dc.DrawEllipse(beam,null,new Point(x,250),45+46*k,10+14*k);
            }
            Line(x-13,228,x-13,112,5,"#101F32");
            Line(x-14,113,x+4,106,5,"#101F32");
            Box(x-9,104,24,8,"#101F32",3);
            Box(x-6,110,18,5,l.Fault?"#ED635E":k>0?"#FFF3B3":"#94A8BF",2);
            if (l == Selected || visible.Count <= 14)
            {
                Box(x-30,52,60,41,l==Selected?"#FFD65A":"#10233E",7);
                string text=l==Selected?"#11223F":"#FFFFFF";
                Label(x,53,l.Fault?"Збій":$"{l.Actual:0} %",text);
                Label(x,73,l.Broken?"Датчик":"№"+l.Info.Id,text,11);
            }
        }
        foreach(var a in traffic)
        {
            double x=a.X;
            if (a.Car)
            {
                Box(x-22,275,44,20,"#F5B23B",7);
                Box(x-17,278,14,12,"#253B50",3); Box(x+1,278,15,12,"#253B50",3);
                Box(x-34,289,69,17,"#F5B23B",5);Box(x+27,292,8,5,"#FFFADC");
                foreach(int d in new[]{-21,21}) {Dot(x+d,305,8,"#0C1E32");Dot(x+d,305,4,"#8A9CAF");}
            }
            else
            {
                double step=7*Math.Sin(x/6);
                Line(x,231,x+step,245,4,"#112C4A"); Line(x,231,x-step,245,4,"#112C4A");
                Line(x,214,x,232,9,"#E87759"); Line(x,218,x+step,229,4,"#F7A77A");
                Dot(x,208,6,"#FFD5A5");Box(x-7,201,13,5,"#182E4D",2);
            }
        }
        dc.Pop();
        if (Selected is Lamp s)
        {
            var p = s.Info.Profile;
            double hold = s.Memory.LastMotion is DateTime last ? Math.Max(0,p.AfterMotion-(DateTime.UtcNow-last).TotalSeconds) : 0;
            var countdown = s.Memory.Since is DateTime since ?
                $" · до переходу {Math.Max(0,p.Hold-(DateTime.UtcNow-since).TotalSeconds):0} с" :
                hold>0 ? $" · після руху лишилося {hold:0} с" : "";
            SelectedInfo.Text = $"{s.Info.Code}   ·   {Mode(s.Mode)}   ·   Фактично {s.Actual:0.#} %   ·   Пороги {p.On:0.#} / {p.Off:0.#} лк"+
                (s.Fault?" · відмова лампи":s.Broken?" · датчик недоступний":countdown);
        }
    }
}
