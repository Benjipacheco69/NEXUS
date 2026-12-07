// NEXUS — H3 / v2.0 (WinForms)
// Todo el juego en un solo archivo: lógica, mapa 2D, combate, pantallas, diálogos y audio.
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;

namespace Nexus.WinForms;

// ══════════════════════════════════════════════════════════════════════
// Form1
// ══════════════════════════════════════════════════════════════════════
public partial class Form1 : Form
{
    Control? current;

    const string HelpText =
        "OBJETIVO\n" +
        "Cruza el sector hasta la anomalía (esquina opuesta), consigue el núcleo, derrota al Guardián y regresa al punto de extracción (0,0).\n\n" +
        "MOVIMIENTO\n" +
        "WASD / flechas, o clic en una sala adyacente del mapa 2D. Cada paso cuesta energía (3, o 2 si eres Explorador) y 1 de estabilidad.\n\n" +
        "COMBATE POR TURNOS\n" +
        "A atacar · D defender (−60% de daño) · F habilidad · Q analizar · X huir · 1-8 usar objeto. " +
        "Analiza a la entidad para ver su intención: si carga un golpe pesado, defiéndete.\n\n" +
        "RECURSOS\n" +
        "Energía = vida. Estabilidad baja (<30) provoca fallos en tus ataques. Si cualquiera llega a 0, la inmersión termina.\n\n" +
        "MAPA\n" +
        "Se genera distinto en cada partida. Cápsulas, santuarios, registros de IRIS, un mercader (fragmentos) y entidades hostiles. " +
        "Descansar fuera de zonas seguras puede atraer enemigos.";

    public Form1()
    {
        InitializeComponent();
        Text = "NEXUS  —  H3 / v2.0";
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Body(10);
        MinimumSize = new Size(1180, 760);
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized;
        DoubleBuffered = true;
        Task.Run(Sfx.Init);
        FormClosed += (_, _) => Sfx.Shutdown();
        ShowIntro();
    }

    void Swap(Control next)
    {
        SuspendLayout();
        next.Dock = DockStyle.Fill;
        Controls.Add(next);
        var old = current;
        current = next;
        if (old != null) { Controls.Remove(old); old.Dispose(); }
        ResumeLayout(true);
        next.Focus();
    }

    void ShowIntro()
    {
        var intro = new IntroScreen();
        intro.Finished += ShowMenu;
        Swap(intro);
    }

    void ShowMenu()
    {
        Swap(new MenuScreen(ShowRegistration, ShowHelp, Close));
        Sfx.StartMusic();
    }

    void ShowHelp() => Dlg.Info(this, "CÓMO JUGAR", HelpText, Theme.Cyan);

    void ShowRegistration()
    {
        var reg = new RegistrationScreen();
        reg.Back += ShowMenu;
        reg.Start += StartGame;
        Swap(reg);
    }

    void StartGame(string name, int age, int energy, int stability, Archetype role)
    {
        GameSession session;
        try { session = new GameSession(name, age, energy, stability, role); }
        catch (ArgumentException ex) { Dlg.Info(this, "NEXUS // SISTEMA", ex.Message, Theme.Red); return; }
        var screen = new GameScreen(session);
        screen.Ended += win => ShowResult(session, win);
        screen.ExitRequested += ShowMenu;
        Swap(screen);
    }

    void ShowResult(GameSession session, bool win) => Swap(new ResultScreen(session, win, ShowRegistration, ShowMenu));

    // Las teclas se capturan aquí para que las flechas no muevan el foco entre controles.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.Modifiers) == 0)
        {
            if (current is IntroScreen intro) { intro.Advance(); return true; }
            if (current is GameScreen game && game.HandleKey(keyData)) return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

// ══════════════════════════════════════════════════════════════════════
// GameCore
// ══════════════════════════════════════════════════════════════════════
// ───────────────────────── Enumeraciones ─────────────────────────
internal enum Zone { Vacio, Extraccion, Anomalia, Obstaculo, Cofre, Enemigo, Trampa, Registro, Santuario, Mercader }
internal enum EnemyKind { Criatura, Robot, Espectro, Guardian }
internal enum EnemyIntent { Golpe, Carga, Guardia, Drenaje }
internal enum ItemKind { Celula, Escudo, Modulo, Estabilizador, Granada, Analizador, Escaner }
internal enum GamePhase { Explore, Combat, Won, Lost }
internal enum LogKind { Info, Good, Bad, Warn, Story, System }
internal enum FxKind { Damage, Crit, Dodge, Block, Heal, Info }
internal enum PendingKind { Shop, Lore, LevelUp }
internal enum Archetype { Vanguardia, Tecnico, Explorador }

// ───────────────────────── Datos del mundo ─────────────────────────
internal sealed class Cell
{
    public Zone Type;
    public bool Revealed, Visited, Resolved;
}

internal sealed class Item
{
    public ItemKind Kind { get; }
    public string Name { get; }
    public int Value { get; }
    public int Price { get; }
    public string Description { get; }
    public Color Color { get; }

    public Item(ItemKind kind)
    {
        Kind = kind;
        var d = kind switch
        {
            ItemKind.Celula => ("Célula de energía", 25, 15, "Recupera 25 de energía.", Theme.Cyan),
            ItemKind.Escudo => ("Escudo de fase", 20, 20, "Añade 20 puntos de escudo.", Color.FromArgb(90, 150, 255)),
            ItemKind.Modulo => ("Módulo de ataque", 5, 45, "Aumenta el ataque en 5 (permanente).", Theme.Red),
            ItemKind.Estabilizador => ("Estabilizador", 25, 20, "Recupera 25 de estabilidad.", Theme.Violet),
            ItemKind.Granada => ("Granada de pulso", 28, 28, "28 de daño a la entidad (ignora armadura).", Theme.Amber),
            ItemKind.Analizador => ("Analizador", 0, 30, "Permite analizar entidades: revela sus intenciones.", Theme.Green),
            _ => ("Chip de escaneo", 3, 25, "Revela el mapa en un radio de 3 zonas.", Color.FromArgb(120, 220, 255)),
        };
        Name = d.Item1; Value = d.Item2; Price = d.Item3; Description = d.Item4; Color = d.Item5;
    }
}

internal sealed class Enemy
{
    public string Name { get; }
    public EnemyKind Kind { get; }
    public int Hp { get; set; }
    public int MaxHp { get; }
    public int Atk { get; set; }
    public int XpReward { get; }
    public int Frag { get; }
    public EnemyIntent Intent { get; set; } = EnemyIntent.Golpe;
    public bool Analyzed { get; set; }
    public bool Stunned { get; set; }
    public bool Phase2 { get; set; }

    public Enemy(string name, EnemyKind kind, int hp, int atk, int xp, int frag)
    {
        Name = name; Kind = kind; Hp = hp; MaxHp = hp; Atk = atk; XpReward = xp; Frag = frag;
    }

    public static Enemy Make(EnemyKind kind, int tier) => kind switch
    {
        EnemyKind.Criatura => new Enemy("Criatura de la anomalía", kind, 30 + 10 * tier, 9 + 2 * tier, 20 + 5 * tier, 6 + 3 * tier),
        EnemyKind.Robot => new Enemy("Robot centinela", kind, 30 + 10 * tier, 6 + 2 * tier, 30 + 5 * tier, 8 + 3 * tier),
        EnemyKind.Espectro => new Enemy("Espectro de datos", kind, 24 + 8 * tier, 7 + 2 * tier, 28 + 5 * tier, 10 + 3 * tier),
        _ => new Enemy("Guardián de la anomalía", kind, 110, 11, 80, 40),
    };

    public void RollIntent(Random rng)
    {
        int n = rng.Next(100);
        switch (Kind)
        {
            case EnemyKind.Criatura: Intent = n < 60 ? EnemyIntent.Golpe : n < 85 ? EnemyIntent.Carga : EnemyIntent.Guardia; break;
            case EnemyKind.Robot: Intent = n < 50 ? EnemyIntent.Golpe : n < 75 ? EnemyIntent.Guardia : EnemyIntent.Carga; break;
            case EnemyKind.Espectro: Intent = n < 50 ? EnemyIntent.Golpe : n < 85 ? EnemyIntent.Drenaje : EnemyIntent.Carga; break;
            default:
                if (Phase2) Intent = n < 35 ? EnemyIntent.Golpe : n < 70 ? EnemyIntent.Carga : EnemyIntent.Drenaje;
                else Intent = n < 50 ? EnemyIntent.Golpe : n < 70 ? EnemyIntent.Carga : n < 85 ? EnemyIntent.Drenaje : EnemyIntent.Guardia;
                break;
        }
    }
}

// ───────────────────────── Sesión de juego ─────────────────────────
internal sealed class GameSession
{
    public const int N = 7;
    public const int MaxItems = 8;

    static readonly string[] LoreTexts =
    {
        "Año 2297. NEXUS Systems abrió la Capa 7 para estudiar un eco en la realidad: una señal que repite el nombre de cada cadete antes de que entre.",
        "Los cadetes anteriores no fallaron. Cruzaron. Lo que regresó de la anomalía no eran ellos: eran copias estables, sin miedo y sin recuerdos.",
        "El Guardián no protege la anomalía. Protege el núcleo: es el último ancla de la simulación. Si se apaga, la Capa 7 colapsa… y lo que está encima también.",
        "IRIS te ocultó algo por omisión: tu misión no es solo traer el núcleo. Es demostrar que todavía eres tú quien regresa. Vigila tu estabilidad.",
    };

    static readonly string[] Flavor =
    {
        "Silencio estático. Solo el eco de tus pasos digitales.",
        "Fragmentos de código flotan a tu alrededor, sin sentido.",
        "Una brisa fría atraviesa el traje. No hay nada aquí.",
        "El suelo parpadea entre píxeles y polvo. Zona vacía.",
        "IRIS susurra: «Sin lecturas relevantes en este sector».",
    };

    public static readonly (string Name, string Desc)[] Perks =
    {
        ("Reactor ampliado", "+15 de energía máxima y recuperas 25 de energía."),
        ("Núcleo de combate", "+3 de ataque permanente."),
        ("Anclaje de realidad", "+10 de estabilidad máxima y recuperas 20 de estabilidad."),
    };

    readonly Random rng = new();
    bool defending, evading;

    public Cell[,] Map { get; } = new Cell[N, N];
    public string Name { get; }
    public Archetype Role { get; }
    public int Level { get; private set; } = 1;
    public int Xp { get; private set; }
    public int TotalXp { get; private set; }
    public int XpNext => 40 + Level * 20;
    public int Energy { get; private set; }
    public int MaxEnergy { get; private set; } = 100;
    public int Stability { get; private set; }
    public int MaxStability { get; private set; } = 100;
    public int Atk { get; private set; } = 10;
    public int Shield { get; private set; }
    public int Fragments { get; private set; }
    public int Clues { get; private set; }
    public int Kills { get; private set; }
    public int Moves { get; private set; }
    public int Explored { get; private set; }
    public int Row { get; private set; }
    public int Col { get; private set; }
    public int SightRadius { get; private set; } = 1;
    public int CritChance { get; private set; } = 12;
    public int SkillCd { get; private set; }
    public int LoreFound { get; private set; }
    public GamePhase Phase { get; private set; } = GamePhase.Explore;
    public Enemy? Foe { get; private set; }
    public bool Defending => defending;
    public bool Evading => evading;
    public bool[] Done { get; } = new bool[4];
    public string[] Objectives { get; } =
    {
        "Llegar a la zona de anomalía", "Encontrar el núcleo energético",
        "Sobrevivir al encuentro con la entidad", "Regresar al punto de extracción",
    };
    public List<Item> Items { get; } = new();
    public List<Item> ShopStock { get; } = new();
    public List<(int r, int c)> Trail { get; } = new();
    public Queue<(PendingKind Kind, string Title, string Text)> Pending { get; } = new();
    Cell? combatCell;

    public event Action<string, LogKind>? Logged;
    public event Action<bool, FxKind, string>? Fx;
    public event Action<string>? Cue;

    // ── Propiedades derivadas ──
    public bool InCombat => Phase == GamePhase.Combat && Foe != null;
    bool Locked => Phase == GamePhase.Won || Phase == GamePhase.Lost;
    public string RoleName => Role switch { Archetype.Vanguardia => "Vanguardia", Archetype.Tecnico => "Técnico", _ => "Explorador" };
    public string SkillName => Role switch { Archetype.Vanguardia => "Golpe de ruptura", Archetype.Tecnico => "Sobrecarga", _ => "Evasión táctica" };
    public int SkillCost => Role switch { Archetype.Vanguardia => 10, Archetype.Tecnico => 8, _ => 6 };
    public int SkillMaxCd => Role == Archetype.Tecnico ? 4 : 3;
    public string ExploreSkillName => Role switch { Archetype.Vanguardia => "Adrenalina", Archetype.Tecnico => "Recalibrar", _ => "Pulso de escaneo" };
    public int ExploreSkillCost => Role switch { Archetype.Vanguardia => 0, Archetype.Tecnico => 10, _ => 5 };
    public bool HasAnalyzer => Items.Any(i => i.Kind == ItemKind.Analizador);
    public Cell At(int r, int c) => Map[r, c];

    public string Hint
    {
        get
        {
            if (!Done[0]) return $"Rumbo a la anomalía ({N - 1},{N - 1}). Distancia: {(N - 1 - Row) + (N - 1 - Col)}.";
            if (!Done[2]) return "Derrota al Guardián de la anomalía.";
            if (!Done[3]) return $"Núcleo asegurado. Regresa a extracción (0,0). Distancia: {Row + Col}.";
            return "Misión completada.";
        }
    }

    public int Score => TotalXp + Clues * 40 + Kills * 15 + Fragments + Energy + Stability + (Done[3] ? 250 : 0) - Moves * 2;
    public string Rank => !Done[3] ? "D" : Score >= 900 ? "S" : Score >= 750 ? "A" : Score >= 600 ? "B" : "C";

    public static string ZoneName(Zone z) => z switch
    {
        Zone.Vacio => "Zona vacía",
        Zone.Extraccion => "Punto de extracción",
        Zone.Anomalia => "Anomalía",
        Zone.Obstaculo => "Muro de datos",
        Zone.Cofre => "Cápsula de suministros",
        Zone.Enemigo => "Señal hostil",
        Zone.Trampa => "Distorsión inestable",
        Zone.Registro => "Registro de IRIS",
        Zone.Santuario => "Santuario de IRIS",
        _ => "Mercader IRIS",
    };

    // ── Construcción ──
    public GameSession(string name, int age, int energy, int stability, Archetype role)
    {
        if (age < 18 || energy < 30 || stability < 40)
            throw new ArgumentException("Requisitos: edad >= 18, energía >= 30 y estabilidad >= 40.");
        Name = name; Role = role;
        Energy = Math.Min(100, energy);
        Stability = Math.Min(100, stability);
        Items.Add(new Item(ItemKind.Celula));
        Items.Add(new Item(ItemKind.Analizador));
        switch (role)
        {
            case Archetype.Vanguardia: Atk += 4; Shield = 10; CritChance = 18; break;
            case Archetype.Tecnico: Clues = 1; break;
            default: SightRadius = 2; Items.Add(new Item(ItemKind.Escaner)); break;
        }
        foreach (var k in new[] { ItemKind.Celula, ItemKind.Estabilizador, ItemKind.Escudo, ItemKind.Granada, ItemKind.Modulo, ItemKind.Escaner })
            ShopStock.Add(new Item(k));
        Generate();
        var start = Map[0, 0];
        start.Visited = true; start.Resolved = true;
        Reveal(0, 0, SightRadius);
        Trail.Add((0, 0));
        Explored = 1;
    }

    public void Begin()
    {
        Log($"[IRIS] Inmersión autorizada. Bienvenido, {Name}. Arquetipo: {RoleName}.", LogKind.System);
        Log("[IRIS] Detecto una señal violeta en el extremo opuesto del sector. Ese es tu destino.", LogKind.Story);
        Log("Usa WASD / flechas o haz clic en una zona adyacente para moverte.", LogKind.Info);
    }

    void Log(string text, LogKind kind = LogKind.Info) => Logged?.Invoke(text, kind);
    void FxE(bool onPlayer, FxKind kind, string text) => Fx?.Invoke(onPlayer, kind, text);
    void Sound(string name) => Cue?.Invoke(name);
    bool Warn(string text) { Logged?.Invoke(text, LogKind.Warn); Sound("deny"); return false; }

    // ── Generación procedural del mapa ──
    void Generate()
    {
        while (true)
        {
            for (int r = 0; r < N; r++) for (int c = 0; c < N; c++) Map[r, c] = new Cell();
            Map[0, 0].Type = Zone.Extraccion;
            Map[N - 1, N - 1].Type = Zone.Anomalia;

            var free = new List<(int r, int c)>();
            for (int r = 0; r < N; r++)
                for (int c = 0; c < N; c++)
                    if (!(r == 0 && c == 0) && !(r == N - 1 && c == N - 1)) free.Add((r, c));
            Shuffle(free);

            const int walls = 7;
            for (int i = 0; i < walls; i++) Map[free[i].r, free[i].c].Type = Zone.Obstaculo;
            if (!Connected()) continue;

            var rest = free.Skip(walls).ToList();
            int idx = 0;
            void Put(Zone z, int count)
            {
                for (int k = 0; k < count && idx < rest.Count; k++, idx++) Map[rest[idx].r, rest[idx].c].Type = z;
            }
            Put(Zone.Registro, 4); Put(Zone.Santuario, 2); Put(Zone.Mercader, 1);
            Put(Zone.Cofre, 5); Put(Zone.Enemigo, 9); Put(Zone.Trampa, 4);
            break;
        }
    }

    void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    bool Connected()
    {
        var seen = new bool[N, N];
        var q = new Queue<(int r, int c)>();
        q.Enqueue((0, 0)); seen[0, 0] = true;
        int count = 1, total = 0;
        foreach (var cell in Map) if (cell.Type != Zone.Obstaculo) total++;
        int[] dr = { -1, 1, 0, 0 };
        int[] dc = { 0, 0, -1, 1 };
        while (q.Count > 0)
        {
            var (r, c) = q.Dequeue();
            for (int i = 0; i < 4; i++)
            {
                int nr = r + dr[i], nc = c + dc[i];
                if (nr < 0 || nr >= N || nc < 0 || nc >= N || seen[nr, nc] || Map[nr, nc].Type == Zone.Obstaculo) continue;
                seen[nr, nc] = true; count++; q.Enqueue((nr, nc));
            }
        }
        return count == total;
    }

    void Reveal(int r, int c, int radius)
    {
        for (int rr = r - radius; rr <= r + radius; rr++)
            for (int cc = c - radius; cc <= c + radius; cc++)
                if (rr >= 0 && rr < N && cc >= 0 && cc < N) Map[rr, cc].Revealed = true;
    }

    static int Tier(int r, int c) { int d = r + c; return d < 5 ? 0 : d < 9 ? 1 : 2; }

    Enemy RandomEnemy(int tier)
    {
        int n = rng.Next(100);
        var kind = n < 40 ? EnemyKind.Criatura : n < 70 ? EnemyKind.Robot : EnemyKind.Espectro;
        return Enemy.Make(kind, tier);
    }

    Item RandomLoot()
    {
        int n = rng.Next(100);
        var kind = n < 28 ? ItemKind.Celula : n < 48 ? ItemKind.Estabilizador : n < 68 ? ItemKind.Escudo
                 : n < 82 ? ItemKind.Granada : n < 94 ? ItemKind.Modulo : ItemKind.Escaner;
        return new Item(kind);
    }

    // ── Exploración ──
    public bool TryMove(int dr, int dc)
    {
        if (Locked) return false;
        if (Phase != GamePhase.Explore) return Warn("No puedes desplazarte con una entidad cerca.");
        int r = Row + dr, c = Col + dc;
        if (r < 0 || r >= N || c < 0 || c >= N) return Warn("Límite del sector: no hay nada más allá.");
        var cell = Map[r, c];
        if (cell.Type == Zone.Obstaculo) { cell.Revealed = true; return Warn("Muro de datos: la ruta está bloqueada."); }
        int cost = Role == Archetype.Explorador ? 2 : 3;
        if (Energy <= cost) return Warn("Energía insuficiente para desplazarte. Descansa o usa una célula.");

        Energy -= cost;
        Stability = Math.Max(0, Stability - 1);
        Moves++;
        Row = r; Col = c;
        Trail.Add((r, c));
        if (Trail.Count > 14) Trail.RemoveAt(0);
        if (!cell.Visited) { cell.Visited = true; Explored++; }
        Reveal(r, c, SightRadius);
        Sound("move");
        Log($"Te desplazas a la zona ({r},{c}). Energía -{cost}, estabilidad -1.");
        Arrive(cell);
        CheckDeath();
        return true;
    }

    void Arrive(Cell cell)
    {
        switch (cell.Type)
        {
            case Zone.Anomalia:
                if (!Done[0])
                {
                    Done[0] = true; Done[1] = true;
                    Sound("alarm");
                    Log("ANOMALÍA DETECTADA. Encuentras el núcleo energético… y el Guardián despierta.", LogKind.Story);
                    StartCombat(Enemy.Make(EnemyKind.Guardian, 2), cell);
                }
                else if (!Done[2]) StartCombat(Enemy.Make(EnemyKind.Guardian, 2), cell);
                else Log("La anomalía está inerte. Ya no queda nada que hacer aquí.", LogKind.System);
                break;
            case Zone.Extraccion:
                if (Done[0] && Done[1] && Done[2]) CompleteMission();
                else Log("Punto de extracción: zona segura. Aún faltan objetivos de la misión.", LogKind.System);
                break;
            case Zone.Vacio:
                if (!cell.Resolved) { cell.Resolved = true; Log(Flavor[rng.Next(Flavor.Length)]); }
                break;
            case Zone.Cofre: if (!cell.Resolved) OpenChest(cell); break;
            case Zone.Enemigo:
                if (!cell.Resolved) { StartCombat(RandomEnemy(Tier(Row, Col)), cell); Sound("alarm"); }
                else Log("Zona despejada. Sin amenazas.");
                break;
            case Zone.Trampa: if (!cell.Resolved) Trap(cell); break;
            case Zone.Registro: if (!cell.Resolved) FoundLore(cell); break;
            case Zone.Santuario: Sanctuary(cell); break;
            case Zone.Mercader:
                Log("Mercader IRIS: ofrece suministros a cambio de fragmentos.", LogKind.System);
                Pending.Enqueue((PendingKind.Shop, "", ""));
                break;
        }
    }

    void OpenChest(Cell cell)
    {
        if (Items.Count >= MaxItems)
        {
            Log("Cápsula de suministros hallada, pero tu inventario está lleno. Libera espacio y regresa.", LogKind.Warn);
            return;
        }
        var loot = RandomLoot();
        int frag = rng.Next(8, 21);
        cell.Resolved = true;
        Items.Add(loot); Fragments += frag;
        Sound("pickup");
        Log($"CÁPSULA ABIERTA: {loot.Name} y {frag} fragmentos.", LogKind.Good);
    }

    void Trap(Cell cell)
    {
        cell.Resolved = true;
        Sound("hurt");
        switch (rng.Next(3))
        {
            case 0:
                Stability = Math.Max(0, Stability - 10);
                FxE(true, FxKind.Damage, "-10 EST");
                Log("DISTORSIÓN: la realidad se pliega sobre sí misma. Estabilidad -10.", LogKind.Bad); break;
            case 1:
                Energy = Math.Max(0, Energy - 10);
                FxE(true, FxKind.Damage, "-10");
                Log("FUGA EN EL TRAJE: energía -10.", LogKind.Bad); break;
            default:
                Energy = Math.Max(0, Energy - 5); Stability = Math.Max(0, Stability - 5);
                FxE(true, FxKind.Damage, "-5 / -5");
                Log("SISTEMA DAÑADO: energía -5, estabilidad -5.", LogKind.Bad); break;
        }
    }

    void FoundLore(Cell cell)
    {
        cell.Resolved = true;
        int n = LoreFound++;
        Clues = Math.Min(3, Clues + 1);
        Fragments += 10;
        Sound("scan");
        Log($"REGISTRO DE IRIS recuperado. Pistas {Clues}/3, +10 fragmentos.", LogKind.Story);
        Pending.Enqueue((PendingKind.Lore, $"REGISTRO IRIS #{n + 1}", LoreTexts[n % LoreTexts.Length]));
    }

    void Sanctuary(Cell cell)
    {
        if (cell.Resolved) { Log("Santuario de IRIS: zona segura. Puedes descansar sin riesgo.", LogKind.System); return; }
        cell.Resolved = true;
        int e0 = Energy, s0 = Stability;
        Energy = Math.Min(MaxEnergy, Energy + 40);
        Stability = Math.Min(MaxStability, Stability + 25);
        Sound("heal");
        FxE(true, FxKind.Heal, $"+{Energy - e0}");
        Log($"SANTUARIO DE IRIS: el traje se repara. Energía +{Energy - e0}, estabilidad +{Stability - s0}.", LogKind.Good);
    }

    public void OpenShop()
    {
        if (Locked) return;
        if (Phase == GamePhase.Explore && Map[Row, Col].Type == Zone.Mercader) Pending.Enqueue((PendingKind.Shop, "", ""));
        else Warn("Aquí no hay ningún mercader.");
    }

    public string Buy(int i)
    {
        if (i < 0 || i >= ShopStock.Count) return "Selecciona un artículo.";
        var it = ShopStock[i];
        if (Items.Count >= MaxItems) return "Inventario lleno.";
        if (Fragments < it.Price) return "Fragmentos insuficientes.";
        Fragments -= it.Price;
        Items.Add(new Item(it.Kind));
        Sound("pickup");
        Log($"Compras {it.Name} por {it.Price} fragmentos.", LogKind.Good);
        return $"Adquirido: {it.Name}.";
    }

    public void AnalyzeZone()
    {
        if (Locked) return;
        if (Phase != GamePhase.Explore) { Warn("Hay una entidad cerca."); return; }
        if (Energy <= 8) { Warn("Energía insuficiente para analizar."); return; }
        Energy -= 8;
        Reveal(Row, Col, 2);
        Sound("scan");
        if (Clues < 3) { Clues++; Log($"Análisis completado. Energía -8. Pista IRIS {Clues}/3. Sensores ampliados.", LogKind.Story); }
        else Log("Análisis completado. Energía -8. Sensores ampliados (ya tienes las 3 pistas).");
        CheckDeath();
    }

    public void Rest()
    {
        if (Locked) return;
        if (Phase != GamePhase.Explore) { Warn("No puedes descansar con una entidad cerca."); return; }
        if (Energy >= MaxEnergy) { Warn("Tu energía ya está al máximo."); return; }
        var cell = Map[Row, Col];
        bool safe = cell.Type == Zone.Extraccion || cell.Type == Zone.Santuario;
        int before = Energy;
        Energy = Math.Min(MaxEnergy, Energy + 15);
        Sound("heal");
        FxE(true, FxKind.Heal, $"+{Energy - before}");
        Log($"Descansas y recuperas {Energy - before} de energía{(safe ? " (zona segura)" : "")}.", LogKind.Good);
        if (!safe && rng.Next(100) < 30)
        {
            Log("¡El ruido atrae a una entidad!", LogKind.Bad);
            Sound("alarm");
            StartCombat(RandomEnemy(Tier(Row, Col)), null);
        }
    }

    // ── Habilidades ──
    public void DoSkill()
    {
        if (Locked) return;
        if (Phase == GamePhase.Combat) { CombatSkill(); return; }
        switch (Role)
        {
            case Archetype.Vanguardia:
                if (Stability <= 8) { Warn("Estabilidad demasiado baja para la adrenalina."); return; }
                Energy = Math.Min(MaxEnergy, Energy + 10); Stability -= 6;
                Sound("heal"); FxE(true, FxKind.Heal, "+10");
                Log("ADRENALINA: +10 energía, -6 estabilidad.", LogKind.Good); break;
            case Archetype.Tecnico:
                if (Energy <= 10) { Warn("Energía insuficiente para recalibrar."); return; }
                Energy -= 10; Stability = Math.Min(MaxStability, Stability + 12);
                Sound("heal"); FxE(true, FxKind.Heal, "+12 EST");
                Log("RECALIBRAR: energía -10, estabilidad +12.", LogKind.Good); break;
            default:
                if (Energy <= 5) { Warn("Energía insuficiente para el pulso."); return; }
                Energy -= 5; Reveal(Row, Col, 3);
                Sound("scan");
                Log("PULSO DE ESCANEO: sensores ampliados a 3 zonas. Energía -5.", LogKind.Story); break;
        }
        CheckDeath();
    }

    void CombatSkill()
    {
        if (!InCombat) return;
        var e = Foe!;
        if (SkillCd > 0) { Warn($"{SkillName} en recarga ({SkillCd})."); return; }
        if (Energy <= SkillCost) { Warn("Energía insuficiente para la habilidad."); return; }
        Energy -= SkillCost;
        SkillCd = SkillMaxCd + 1;
        switch (Role)
        {
            case Archetype.Vanguardia:
                {
                    int dmg = Atk * 2 + rng.Next(0, 4);
                    if (e.Kind == EnemyKind.Guardian && Clues >= 3) dmg = (int)(dmg * 1.25);
                    Sound("crit");
                    Log("¡GOLPE DE RUPTURA! Atraviesas armadura y guardia.", LogKind.Good);
                    DealToEnemy(dmg, true);
                    break;
                }
            case Archetype.Tecnico:
                {
                    int dmg = 8 + Atk / 2;
                    Sound("crit");
                    Log("¡SOBRECARGA! Un pulso eléctrico recorre a la entidad.", LogKind.Good);
                    DealToEnemy(dmg, false);
                    if (e.Hp > 0)
                    {
                        if (e.Kind == EnemyKind.Guardian) Log("El Guardián resiste el aturdimiento.", LogKind.Warn);
                        else { e.Stunned = true; Log($"{e.Name} queda aturdido.", LogKind.Good); }
                    }
                    break;
                }
            default:
                evading = true;
                FxE(true, FxKind.Block, "EVASIÓN");
                Sound("scan");
                Log("EVASIÓN TÁCTICA: esquivarás el próximo ataque.", LogKind.Good);
                break;
        }
        if (e.Hp <= 0) { Victory(); return; }
        EnemyTurn();
    }

    // ── Combate ──
    void StartCombat(Enemy e, Cell? cell)
    {
        Foe = e; combatCell = cell; Phase = GamePhase.Combat;
        defending = false; evading = false; SkillCd = 0;
        e.RollIntent(rng);
        Log($"ENTIDAD DETECTADA: {e.Name} (HP {e.MaxHp}).", LogKind.Bad);
    }

    bool NeedCombat()
    {
        if (Locked) return false;
        if (!InCombat) { Warn("No hay ninguna entidad con la que combatir."); return false; }
        return true;
    }

    int MitigateEnemy(Enemy e, int dmg, bool ignoreArmor)
    {
        if (!ignoreArmor)
        {
            if (e.Kind == EnemyKind.Robot) dmg /= 2;
            if (e.Intent == EnemyIntent.Guardia) dmg /= 2;
        }
        if (e.Kind == EnemyKind.Guardian && Clues >= 3) dmg = (int)(dmg * 1.25);
        return Math.Max(1, dmg);
    }

    void DealToEnemy(int dmg, bool crit)
    {
        var e = Foe!;
        e.Hp = Math.Max(0, e.Hp - dmg);
        FxE(false, crit ? FxKind.Crit : FxKind.Damage, $"-{dmg}");
        Sound(crit ? "crit" : "hit");
        Log(crit ? $"¡CRÍTICO! {e.Name} recibe {dmg} de daño." : $"Atacas a {e.Name}: -{dmg}.", crit ? LogKind.Good : LogKind.Info);
    }

    public void DoAttack()
    {
        if (!NeedCombat()) return;
        var e = Foe!;
        if (Stability < 30 && rng.Next(100) < 20)
        {
            Log("La distorsión desvía tu ataque. ¡Fallaste!", LogKind.Bad);
            FxE(false, FxKind.Dodge, "FALLO");
            Sound("deny");
            EnemyTurn(); return;
        }
        if (e.Kind == EnemyKind.Espectro && rng.Next(100) < 25)
        {
            Log("El espectro se desvanece: esquivó tu ataque.", LogKind.Warn);
            FxE(false, FxKind.Dodge, "ESQUIVA");
            Sound("deny");
            EnemyTurn(); return;
        }
        int dmg = Atk + rng.Next(-1, 3);
        bool crit = rng.Next(100) < CritChance;
        if (crit) dmg = (int)(dmg * 1.75);
        dmg = MitigateEnemy(e, dmg, false);
        DealToEnemy(dmg, crit);
        if (e.Hp <= 0) { Victory(); return; }
        EnemyTurn();
    }

    public void DoDefend()
    {
        if (!NeedCombat()) return;
        defending = true;
        int before = Energy;
        Energy = Math.Min(MaxEnergy, Energy + 3);
        FxE(true, FxKind.Block, "DEFENSA");
        Sound("block");
        Log($"Te cubres: el próximo daño se reduce un 60% y recuperas aliento (+{Energy - before}).", LogKind.Good);
        EnemyTurn();
    }

    public void DoFlee()
    {
        if (!NeedCombat()) return;
        var e = Foe!;
        if (e.Kind == EnemyKind.Guardian) { Warn("No hay escapatoria: el Guardián bloquea la salida."); return; }
        Energy = Math.Max(0, Energy - 5);
        if (CheckDeath()) return;
        if (rng.Next(2) == 0)
        {
            Log("Lograste escapar. Energía -5. La entidad seguirá en esa zona.", LogKind.Good);
            Sound("move");
            EndCombatState();
        }
        else
        {
            Log("No lograste escapar. Energía -5.", LogKind.Bad);
            EnemyTurn();
        }
    }

    public void AnalyzeEntity()
    {
        if (!NeedCombat()) return;
        var e = Foe!;
        if (!HasAnalyzer) { Warn("Necesitas un analizador."); return; }
        e.Analyzed = true;
        Sound("scan");
        string defensa = e.Kind == EnemyKind.Robot ? "blindaje activo (daño a la mitad)" : e.Kind == EnemyKind.Espectro ? "evasiva (25% de esquiva)" : "normal";
        Log($"ANÁLISIS: {e.Name}. HP {e.Hp}/{e.MaxHp}, ataque {e.Atk}, defensa {defensa}.", LogKind.Story);
        if (Role == Archetype.Tecnico) Log("Tu pericia técnica evita perder el turno.", LogKind.Good);
        else EnemyTurn();
    }

    void EnemyTurn()
    {
        var e = Foe;
        if (e == null) return;
        if (SkillCd > 0) SkillCd--;
        if (e.Stunned)
        {
            e.Stunned = false;
            Log($"{e.Name} está aturdido y pierde su turno.", LogKind.Good);
        }
        else
        {
            switch (e.Intent)
            {
                case EnemyIntent.Golpe: Hurt(e.Atk + rng.Next(0, 3), $"{e.Name} te golpea", false); break;
                case EnemyIntent.Carga: Hurt((int)(e.Atk * 1.8) + rng.Next(0, 3), $"¡{e.Name} descarga un golpe devastador!", false); break;
                case EnemyIntent.Drenaje: Hurt(Math.Max(1, e.Atk / 2), $"{e.Name} drena tu estabilidad", true); break;
                default: Log($"{e.Name} se cubre y reduce el daño que recibe.", LogKind.Info); break;
            }
        }
        if (CheckDeath()) return;
        defending = false; evading = false;
        if (e.Kind == EnemyKind.Guardian && !e.Phase2 && e.Hp * 2 <= e.MaxHp)
        {
            e.Phase2 = true; e.Atk += 3;
            Sound("alarm");
            Log("¡El Guardián entra en fase crítica! Su ataque aumenta.", LogKind.Bad);
        }
        e.RollIntent(rng);
    }

    void Hurt(int dmg, string msg, bool drain)
    {
        if (evading)
        {
            Log($"{msg}, pero lo esquivas con maestría.", LogKind.Good);
            FxE(true, FxKind.Dodge, "ESQUIVA");
            Sound("block");
            evading = false;
            return;
        }
        if (defending) dmg = (int)Math.Ceiling(dmg * 0.4);
        int absorbed = Math.Min(Shield, dmg);
        Shield -= absorbed;
        int real = dmg - absorbed;
        Energy = Math.Max(0, Energy - real);
        if (drain) Stability = Math.Max(0, Stability - 4);
        Sound(real > 0 ? "hurt" : "block");
        FxE(true, real > 0 ? FxKind.Damage : FxKind.Block, real > 0 ? $"-{real}" : $"ESCUDO -{absorbed}");
        Log($"{msg}: -{real} energía{(absorbed > 0 ? $" (el escudo absorbió {absorbed})" : "")}{(drain ? ", estabilidad -4" : "")}.", LogKind.Bad);
    }

    void EndCombatState()
    {
        Foe = null; combatCell = null; Phase = GamePhase.Explore;
        defending = false; evading = false; SkillCd = 0;
    }

    void Victory()
    {
        var e = Foe!;
        Kills++;
        Fragments += e.Frag;
        Log($"{e.Name} derrotado. +{e.XpReward} XP, +{e.Frag} fragmentos.", LogKind.Good);
        if (e.Kind == EnemyKind.Guardian)
        {
            Done[2] = true;
            Log("El Guardián se desintegra. El núcleo es tuyo: regresa al punto de extracción (0,0).", LogKind.Story);
        }
        else if (rng.Next(100) < 30 && Items.Count < MaxItems)
        {
            var drop = RandomLoot();
            Items.Add(drop);
            Log($"La entidad suelta: {drop.Name}.", LogKind.Good);
        }
        if (combatCell != null) combatCell.Resolved = true;
        EndCombatState();
        GainXp(e.XpReward);
    }

    // ── Objetos ──
    public bool UseItem(int index)
    {
        if (Locked) return false;
        if (index < 0 || index >= Items.Count) return false;
        var it = Items[index];
        switch (it.Kind)
        {
            case ItemKind.Analizador:
                return Warn("El analizador se usa con la acción ANALIZAR (en combate).");
            case ItemKind.Escaner:
                if (InCombat) return Warn("No puedes escanear con una entidad encima.");
                Reveal(Row, Col, it.Value);
                Sound("scan");
                Log("Chip de escaneo activado: el mapa se revela a tu alrededor.", LogKind.Story);
                break;
            case ItemKind.Granada:
                if (!InCombat) return Warn("La granada solo puede lanzarse en combate.");
                Items.RemoveAt(index);
                Log("Lanzas una granada de pulso.", LogKind.Good);
                DealToEnemy(MitigateEnemy(Foe!, it.Value, true), false);
                if (Foe!.Hp <= 0) Victory(); else EnemyTurn();
                return true;
            case ItemKind.Celula:
                {
                    int before = Energy;
                    Energy = Math.Min(MaxEnergy, Energy + it.Value);
                    Sound("heal"); FxE(true, FxKind.Heal, $"+{Energy - before}");
                    Log($"Energía recuperada: +{Energy - before}. Total {Energy}/{MaxEnergy}.", LogKind.Good);
                    break;
                }
            case ItemKind.Escudo:
                Shield += it.Value;
                Sound("block"); FxE(true, FxKind.Block, $"+{it.Value} ESC");
                Log($"Escudo activado: {Shield} puntos.", LogKind.Good);
                break;
            case ItemKind.Estabilizador:
                {
                    int before = Stability;
                    Stability = Math.Min(MaxStability, Stability + it.Value);
                    Sound("heal"); FxE(true, FxKind.Heal, $"+{Stability - before} EST");
                    Log($"Estabilidad recuperada: +{Stability - before}.", LogKind.Good);
                    break;
                }
            default:
                Atk += it.Value;
                Sound("levelup");
                Log($"Módulo instalado. Ataque aumentado a {Atk}.", LogKind.Good);
                break;
        }
        Items.RemoveAt(index);
        if (InCombat) EnemyTurn();
        return true;
    }

    // ── Progresión ──
    void GainXp(int amount)
    {
        TotalXp += amount; Xp += amount;
        while (Xp >= XpNext)
        {
            Xp -= XpNext;
            Level++;
            Energy = Math.Min(MaxEnergy, Energy + 10);
            Sound("levelup");
            Log($"¡NIVEL {Level}! Elige una mejora.", LogKind.Good);
            Pending.Enqueue((PendingKind.LevelUp, $"NIVEL {Level}", ""));
        }
    }

    public void ApplyPerk(int i)
    {
        switch (i)
        {
            case 0: MaxEnergy += 15; Energy = Math.Min(MaxEnergy, Energy + 25); break;
            case 1: Atk += 3; break;
            default: MaxStability += 10; Stability = Math.Min(MaxStability, Stability + 20); break;
        }
        Log($"Mejora aplicada: {Perks[Math.Clamp(i, 0, Perks.Length - 1)].Name}.", LogKind.Good);
    }

    void CompleteMission()
    {
        Done[3] = true;
        Atk += 10;
        TotalXp += 100;
        Phase = GamePhase.Won;
        Log("Has regresado al punto de extracción. MISIÓN CUMPLIDA: +100 XP y módulo desconocido (+10 ataque).", LogKind.Story);
    }

    bool CheckDeath()
    {
        if (Locked) return true;
        if (Energy > 0 && Stability > 0) return false;
        Phase = GamePhase.Lost;
        Log(Energy <= 0 ? "Tu energía se agotó. La señal del cadete se pierde en el vacío…"
                        : "Tu estabilidad colapsó. Te disuelves en la anomalía…", LogKind.Bad);
        return true;
    }
}

// ══════════════════════════════════════════════════════════════════════
// Ui
// ══════════════════════════════════════════════════════════════════════
// ───────────────────────── Tema ─────────────────────────
internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(5, 9, 18);
    public static readonly Color Panel = Color.FromArgb(12, 24, 40);
    public static readonly Color Panel2 = Color.FromArgb(20, 38, 60);
    public static readonly Color Line = Color.FromArgb(40, 84, 110);
    public static readonly Color Cyan = Color.FromArgb(48, 210, 238);
    public static readonly Color Amber = Color.FromArgb(255, 193, 64);
    public static readonly Color Red = Color.FromArgb(255, 91, 105);
    public static readonly Color Green = Color.FromArgb(90, 235, 160);
    public static readonly Color Violet = Color.FromArgb(160, 110, 255);
    public static readonly Color Muted = Color.FromArgb(151, 174, 194);
    public static readonly Color Text = Color.FromArgb(226, 238, 247);

    static readonly Dictionary<string, Font> cache = new();
    static readonly string DisplayFamily = Pick("Bahnschrift", "Segoe UI");
    static readonly string MonoFamily = Pick("Consolas", "Courier New");

    static string Pick(string preferred, string fallback)
    {
        try
        {
            using var f = new FontFamily(preferred);
            return f.IsStyleAvailable(FontStyle.Regular) && f.IsStyleAvailable(FontStyle.Bold) ? f.Name : fallback;
        }
        catch { return fallback; }
    }

    static Font Get(string family, float size, FontStyle style, GraphicsUnit unit)
    {
        string key = $"{family}|{size}|{(int)style}|{(int)unit}";
        lock (cache)
        {
            if (!cache.TryGetValue(key, out var f))
            {
                try { f = new Font(family, size, style, unit); }
                catch { f = new Font("Segoe UI", size, style, unit); }
                cache[key] = f;
            }
            return f;
        }
    }

    public static Font Display(float size, FontStyle style = FontStyle.Bold) => Get(DisplayFamily, size, style, GraphicsUnit.Point);
    public static Font DisplayPx(float px, FontStyle style = FontStyle.Bold) => Get(DisplayFamily, MathF.Round(px), style, GraphicsUnit.Pixel);
    public static Font Body(float size, FontStyle style = FontStyle.Regular) => Get("Segoe UI", size, style, GraphicsUnit.Point);
    public static Font Mono(float size, FontStyle style = FontStyle.Regular) => Get(MonoFamily, size, style, GraphicsUnit.Point);

    public static Color A(Color c, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Max(1f, radius * 2f);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

// ───────────────────────── Utilidades de dibujo ─────────────────────────
internal static class Gfx
{
    static readonly StringFormat Center = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    public static Color Shade(Color c, int d) =>
        Color.FromArgb(c.A, Math.Clamp(c.R + d, 0, 255), Math.Clamp(c.G + d, 0, 255), Math.Clamp(c.B + d, 0, 255));

    public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
    {
        using var b = new SolidBrush(c);
        g.DrawString(s, f, b, x, y);
    }

    public static void TextC(Graphics g, string s, Font f, Color c, RectangleF r)
    {
        using var b = new SolidBrush(c);
        g.DrawString(s, f, b, r, Center);
    }

    public static void TextRight(Graphics g, string s, Font f, Color c, float right, float y)
    {
        var w = g.MeasureString(s, f).Width;
        Text(g, s, f, c, right - w, y);
    }

    public static void Glow(Graphics g, GraphicsPath p, Color c, int layers = 3)
    {
        for (int i = layers; i >= 1; i--)
        {
            using var pen = new Pen(Theme.A(c, 18 * (layers - i + 1)), i * 3f) { LineJoin = LineJoin.Round };
            g.DrawPath(pen, p);
        }
    }

    public static void FillGrad(Graphics g, RectangleF r, Color a, Color b, float radius = 0f)
    {
        if (r.Width < 1 || r.Height < 1) return;
        using var br = new LinearGradientBrush(r, a, b, 90f);
        if (radius <= 0f) { g.FillRectangle(br, r); return; }
        using var p = Theme.Round(r, radius);
        g.FillPath(br, p);
    }

    public static void Bar(Graphics g, RectangleF r, float frac, Color c)
    {
        frac = Math.Clamp(frac, 0f, 1f);
        using (var back = new SolidBrush(Color.FromArgb(14, 24, 38))) g.FillRectangle(back, r);
        if (frac > 0.001f)
        {
            var fr = new RectangleF(r.X, r.Y, Math.Max(2f, r.Width * frac), r.Height);
            using (var br = new LinearGradientBrush(fr, Shade(c, 40), Shade(c, -40), 90f)) g.FillRectangle(br, fr);
            using (var hl = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillRectangle(hl, fr.X, fr.Y, fr.Width, fr.Height / 2.5f);
        }
        using var pen = new Pen(Theme.Line, 1f);
        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
    }

    public static void Frame(Graphics g, RectangleF r, string? title, Color accent)
    {
        if (r.Width < 4 || r.Height < 4) return;
        using var path = Theme.Round(r, 8);
        using (var br = new LinearGradientBrush(r, Color.FromArgb(16, 32, 52), Color.FromArgb(9, 18, 31), 90f)) g.FillPath(br, path);
        using (var pen = new Pen(Theme.A(Theme.Line, 200), 1f)) g.DrawPath(pen, path);
        using (var ac = new Pen(accent, 2f))
        {
            g.DrawLine(ac, r.X + 10, r.Y + 1, r.X + 34, r.Y + 1);
            g.DrawLine(ac, r.Right - 34, r.Bottom - 1, r.Right - 10, r.Bottom - 1);
        }
        if (title != null) Text(g, title, Theme.Body(9, FontStyle.Bold), accent, r.X + 14, r.Y + 9);
    }

    /// <summary>Dibuja el logotipo NEXUS con revelado por letras, brillo y glitch. Devuelve la Y inferior.</summary>
    public static float DrawLogo(Graphics g, float cx, float top, float px, float t, float reveal)
    {
        var font = Theme.DisplayPx(px);
        const string word = "NEXUS";
        var sf = StringFormat.GenericTypographic;
        float spacing = px * 0.22f;
        var w = new float[word.Length];
        float total = 0;
        for (int i = 0; i < word.Length; i++)
        {
            w[i] = g.MeasureString(word[i].ToString(), font, PointF.Empty, sf).Width;
            total += w[i];
        }
        total += spacing * (word.Length - 1);
        float x = cx - total / 2f;
        bool glitch = reveal > 1.6f && (t % 3.2f) > 3.0f;
        for (int i = 0; i < word.Length; i++)
        {
            float lx = x, ly = top;
            x += w[i] + spacing;
            float k = Math.Clamp((reveal - i * 0.16f) / 0.45f, 0f, 1f);
            if (k <= 0f) continue;
            string ch = word[i].ToString();
            float sc = 1.5f - 0.5f * k;
            float mx = lx + w[i] / 2f, my = ly + px * 0.5f;
            var st = g.Save();
            g.TranslateTransform(mx, my);
            g.ScaleTransform(sc, sc);
            g.TranslateTransform(-mx, -my);
            using (var glow = new SolidBrush(Theme.A(Theme.Cyan, (int)(36 * k))))
            {
                g.DrawString(ch, font, glow, lx - 3, ly, sf); g.DrawString(ch, font, glow, lx + 3, ly, sf);
                g.DrawString(ch, font, glow, lx, ly - 3, sf); g.DrawString(ch, font, glow, lx, ly + 3, sf);
            }
            if (glitch)
            {
                using var m = new SolidBrush(Color.FromArgb((int)(150 * k), 255, 60, 160));
                using var c = new SolidBrush(Color.FromArgb((int)(150 * k), 48, 210, 238));
                g.DrawString(ch, font, m, lx - 6, ly, sf);
                g.DrawString(ch, font, c, lx + 6, ly, sf);
            }
            using (var main = new SolidBrush(Color.FromArgb((int)(255 * k), 240, 250, 255))) g.DrawString(ch, font, main, lx, ly, sf);
            g.Restore(st);
        }
        return top + px * 1.1f;
    }
}

// ───────────────────────── Botón NEXUS ─────────────────────────
internal sealed class NexusButton : Button
{
    bool hover, down;
    public bool Primary { get; set; }
    public string? Hotkey { get; set; }
    public Color Accent { get; set; } = Theme.Cyan;

    public NexusButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
        Height = 44;
        Font = Theme.Body(10, FontStyle.Bold);
        ForeColor = Theme.Text;
        BackColor = Color.FromArgb(9, 18, 31);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnClick(EventArgs e) { Sfx.Play("click"); base.OnClick(e); }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width > 4 && Height > 4)
        {
            var old = Region;
            using var p = Theme.Round(new RectangleF(0, 0, Width, Height), 10);
            Region = new Region(p);
            old?.Dispose();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Gfx.Smooth(g);
        g.Clear(Color.FromArgb(9, 18, 31));
        if (Width < 6 || Height < 6) return;
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        Color top = Primary ? Color.FromArgb(8, 112, 140) : Theme.Panel2;
        if (!Enabled) top = Color.FromArgb(18, 28, 40);
        else if (down) top = Gfx.Shade(top, -12);
        else if (hover) top = Gfx.Shade(top, 26);
        using var path = Theme.Round(r, 9);
        using (var br = new LinearGradientBrush(r, top, Gfx.Shade(top, -22), 90f)) g.FillPath(br, path);
        if (Enabled && hover) Gfx.Glow(g, path, Accent, 2);
        using (var pen = new Pen(!Enabled ? Color.FromArgb(32, 48, 64) : (Primary || hover) ? Accent : Theme.Line, 1.4f)) g.DrawPath(pen, path);
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        int pad = Hotkey != null ? 34 : 8;
        TextRenderer.DrawText(g, Text, Font, new Rectangle(8, 0, Math.Max(10, Width - 8 - pad), Height), Enabled ? ForeColor : Color.FromArgb(100, 118, 134), flags);
        if (Hotkey != null)
            TextRenderer.DrawText(g, Hotkey, Theme.Mono(8.5f, FontStyle.Bold), new Rectangle(Width - 34, 0, 28, Height),
                Enabled ? Color.FromArgb(120, 190, 210) : Color.FromArgb(70, 90, 104), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// ───────────────────────── Panel con marco ─────────────────────────
internal sealed class FramePanel : Panel
{
    public string Title { get; set; } = "";
    public Color Accent { get; set; } = Theme.Cyan;

    public FramePanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Padding = new Padding(12, 32, 12, 12);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Gfx.Smooth(e.Graphics);
        e.Graphics.Clear(Theme.Bg);
        Gfx.Frame(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Title, Accent);
    }
}

// ───────────────────────── Estrellas y fondo ─────────────────────────
internal sealed class StarField
{
    readonly float[] x, y, z;
    readonly Random rng = new(11);
    public float Speed { get; set; } = 0.06f;

    public StarField(int count)
    {
        x = new float[count]; y = new float[count]; z = new float[count];
        for (int i = 0; i < count; i++) Reset(i, true);
    }

    void Reset(int i, bool anyDepth)
    {
        x[i] = (float)(rng.NextDouble() * 2 - 1);
        y[i] = (float)(rng.NextDouble() * 2 - 1);
        z[i] = anyDepth ? (float)(rng.NextDouble() * 0.98 + 0.02) : 1f;
    }

    public void Update(float dt)
    {
        for (int i = 0; i < z.Length; i++)
        {
            z[i] -= Speed * dt;
            if (z[i] <= 0.02f) Reset(i, false);
        }
    }

    public void Draw(Graphics g, Rectangle r, Color tint, bool streak)
    {
        float cx = r.Width / 2f, cy = r.Height / 2f, k = Math.Max(r.Width, r.Height) * 0.5f;
        for (int i = 0; i < z.Length; i++)
        {
            float sx = cx + x[i] / z[i] * k * 0.35f, sy = cy + y[i] / z[i] * k * 0.35f;
            if (sx < 0 || sx > r.Width || sy < 0 || sy > r.Height) { Reset(i, false); continue; }
            int a = (int)(255 * (1f - z[i]) * 0.9f);
            float size = 1f + (1f - z[i]) * 2.4f;
            if (streak)
            {
                float z2 = z[i] + Speed * 0.04f;
                float px = cx + x[i] / z2 * k * 0.35f, py = cy + y[i] / z2 * k * 0.35f;
                using var pen = new Pen(Color.FromArgb(Math.Clamp(a, 0, 255), tint), size * 0.8f);
                g.DrawLine(pen, px, py, sx, sy);
            }
            else
            {
                using var br = new SolidBrush(Color.FromArgb(Math.Clamp(a, 0, 255), tint));
                g.FillEllipse(br, sx, sy, size, size);
            }
        }
    }
}

internal static class Backdrop
{
    public static void Draw(Graphics g, Rectangle r, StarField stars, float t, Color tint, bool streak = false)
    {
        if (r.Width < 10 || r.Height < 10) return;
        using (var br = new LinearGradientBrush(r, Color.FromArgb(4, 8, 18), Color.FromArgb(10, 28, 46), 70f)) g.FillRectangle(br, r);
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(r.Width * 0.1f, r.Height * 0.3f, r.Width * 0.8f, r.Height * 0.9f);
            using var pg = new PathGradientBrush(gp) { CenterColor = Theme.A(tint, 38), SurroundColors = new[] { Color.Transparent } };
            g.FillPath(pg, gp);
        }
        stars.Draw(g, r, Color.FromArgb(190, 225, 245), streak);

        float hy = r.Height * 0.62f;
        using (var pen = new Pen(Theme.A(tint, 34), 1f))
        {
            for (int i = -12; i <= 12; i++)
                g.DrawLine(pen, r.Width / 2f + i * r.Width * 0.02f, hy, r.Width / 2f + i * r.Width * 0.14f, r.Height);
            float off = (t * 0.35f) % 1f;
            for (int j = 0; j < 9; j++)
            {
                float p = (j + off) / 9f;
                float y = hy + (r.Height - hy) * p * p;
                g.DrawLine(pen, 0, y, r.Width, y);
            }
        }
        using (var sc = new Pen(Color.FromArgb(14, 0, 0, 0), 1f))
            for (int y = 0; y < r.Height; y += 3) g.DrawLine(sc, 0, y, r.Width, y);
        using (var gp2 = new GraphicsPath())
        {
            gp2.AddRectangle(r);
            using var vg = new PathGradientBrush(gp2) { CenterColor = Color.FromArgb(0, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(170, 0, 0, 0) } };
            g.FillRectangle(vg, r);
        }
    }
}

// ══════════════════════════════════════════════════════════════════════
// Views
// ══════════════════════════════════════════════════════════════════════
// ═════════════════════════════ HUD del cadete ═════════════════════════════
internal sealed class HudView : Control
{
    public GameSession? S { get; set; }
    float t, dEn, dSt, dXp, dSh;
    bool init;

    public HudView() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

    public void Tick(float dt)
    {
        var s = S;
        if (s == null) return;
        t += dt;
        if (!init) { dEn = s.Energy; dSt = s.Stability; dXp = s.Xp; dSh = s.Shield; init = true; }
        float f = Math.Min(1f, dt * 7f);
        dEn += (s.Energy - dEn) * f; dSt += (s.Stability - dSt) * f;
        dXp += (s.Xp - dXp) * f; dSh += (s.Shield - dSh) * f;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g); g.Clear(Theme.Bg);
        var s = S;
        if (s == null || Width < 80) return;
        Gfx.Frame(g, new RectangleF(0, 0, Width - 1, Height - 1), "ESTADO DEL CADETE", Theme.Cyan);
        float x = 16, w = Width - 32, y = 34;
        Gfx.Text(g, s.Name.ToUpperInvariant(), Theme.Display(15), Theme.Text, x, y); y += 26;
        Gfx.Text(g, $"{s.RoleName.ToUpperInvariant()}  ·  NIVEL {s.Level}", Theme.Body(9, FontStyle.Bold), Theme.Muted, x, y); y += 30;
        BarRow(g, "ENERGÍA", $"{s.Energy}/{s.MaxEnergy}", dEn / s.MaxEnergy, Theme.Cyan, x, ref y, w);
        bool crit = s.Stability < 30;
        Color sc = crit ? Color.FromArgb(255, 80 + (int)(40 * Math.Sin(t * 8)), 100) : Theme.Violet;
        BarRow(g, crit ? "ESTABILIDAD  ¡CRÍTICA!" : "ESTABILIDAD", $"{s.Stability}/{s.MaxStability}", dSt / s.MaxStability, sc, x, ref y, w);
        BarRow(g, "ESCUDO", s.Shield.ToString(), Math.Min(1f, dSh / 60f), Color.FromArgb(90, 150, 255), x, ref y, w);
        BarRow(g, "EXPERIENCIA", $"{s.Xp}/{s.XpNext}", dXp / s.XpNext, Theme.Amber, x, ref y, w);
        y += 4;
        float bw = (w - 8) / 2f;
        StatBox(g, "ATAQUE", s.Atk.ToString(), Theme.Red, x, y, bw);
        StatBox(g, "FRAGMENTOS", s.Fragments.ToString(), Theme.Amber, x + bw + 8, y, bw);
        y += 58;
        StatBox(g, "PISTAS IRIS", $"{s.Clues}/3", Theme.Cyan, x, y, bw);
        StatBox(g, "ZONAS", s.Explored.ToString(), Theme.Green, x + bw + 8, y, bw);
    }

    static void BarRow(Graphics g, string label, string value, float frac, Color c, float x, ref float y, float w)
    {
        var f = Theme.Body(8.5f, FontStyle.Bold);
        Gfx.Text(g, label, f, Theme.Muted, x, y);
        Gfx.TextRight(g, value, f, Theme.Text, x + w, y);
        Gfx.Bar(g, new RectangleF(x, y + 18, w, 12), frac, c);
        y += 40;
    }

    static void StatBox(Graphics g, string label, string value, Color c, float x, float y, float w)
    {
        var r = new RectangleF(x, y, w, 50);
        using (var p = Theme.Round(r, 6)) using (var b = new SolidBrush(Color.FromArgb(14, 28, 46))) g.FillPath(b, p);
        Gfx.Text(g, label, Theme.Body(7.5f, FontStyle.Bold), Theme.Muted, x + 8, y + 6);
        Gfx.Text(g, value, Theme.Display(15), c, x + 8, y + 20);
    }
}

// ═════════════════════════════ Misión ═════════════════════════════
internal sealed class MissionView : Control
{
    public GameSession? S { get; set; }

    public MissionView() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g); g.Clear(Theme.Bg);
        var s = S;
        if (s == null || Width < 80) return;
        Gfx.Frame(g, new RectangleF(0, 0, Width - 1, Height - 1), "MISIÓN // LA ANOMALÍA PERDIDA", Theme.Cyan);
        float x = 16, w = Width - 32, y = 36;
        for (int i = 0; i < 4; i++) { Check(g, x, y, w, s.Done[i], s.Objectives[i]); y += 30; }
        using (var pen = new Pen(Theme.Line, 1f)) g.DrawLine(pen, x, y + 2, x + w, y + 2);
        y += 10;
        Gfx.Text(g, "OPCIONALES", Theme.Body(8, FontStyle.Bold), Theme.Muted, x, y); y += 20;
        Check(g, x, y, w, s.Clues >= 3, $"Descifrar 3 pistas IRIS ({s.Clues}/3)"); y += 28;
        Check(g, x, y, w, s.Kills >= 5, $"Derrotar 5 entidades ({Math.Min(s.Kills, 5)}/5)"); y += 28;
        Check(g, x, y, w, s.Explored >= 20, $"Explorar 20 zonas ({Math.Min(s.Explored, 20)}/20)"); y += 34;
        var box = new RectangleF(x, y, w, Math.Max(40, Height - y - 14));
        using (var p = Theme.Round(box, 6)) using (var b = new SolidBrush(Color.FromArgb(18, 40, 62))) g.FillPath(b, p);
        Gfx.Text(g, "RUMBO", Theme.Body(7.5f, FontStyle.Bold), Theme.Cyan, box.X + 10, box.Y + 6);
        using var sb = new SolidBrush(Theme.Text);
        g.DrawString(s.Hint, Theme.Body(9), sb, new RectangleF(box.X + 10, box.Y + 22, box.Width - 20, box.Height - 24));
    }

    static void Check(Graphics g, float x, float y, float w, bool done, string text)
    {
        var c = new RectangleF(x, y + 1, 15, 15);
        if (done)
        {
            using var b = new SolidBrush(Theme.Green); g.FillEllipse(b, c);
            using var p = new Pen(Color.FromArgb(6, 20, 14), 2f);
            g.DrawLines(p, new[] { new PointF(x + 3.5f, y + 9), new PointF(x + 6.5f, y + 12), new PointF(x + 12, y + 5.5f) });
        }
        else { using var p = new Pen(Theme.Muted, 1.5f); g.DrawEllipse(p, c); }
        using var tb = new SolidBrush(done ? Theme.Green : Theme.Text);
        g.DrawString(text, Theme.Body(9), tb, new RectangleF(x + 24, y, w - 24, 22));
    }
}

// ═════════════════════════════ Inventario ═════════════════════════════
internal sealed class InventoryView : Control
{
    public GameSession? S { get; set; }
    public event Action<int>? SlotClicked;
    int hover = -1;
    const int SlotH = 42;

    public InventoryView() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

    RectangleF Slot(int i)
    {
        float pad = 14, gap = 8, sw = (Width - pad * 2 - gap) / 2f;
        int c = i % 2, r = i / 2;
        return new RectangleF(pad + c * (sw + gap), 34 + r * (SlotH + 8), sw, SlotH);
    }

    static string ItemTag(ItemKind k) => k switch
    {
        ItemKind.Celula => "EN", ItemKind.Escudo => "SH", ItemKind.Modulo => "AT", ItemKind.Estabilizador => "ST",
        ItemKind.Granada => "GR", ItemKind.Analizador => "AN", _ => "SC",
    };

    int HitTest(int mx, int my)
    {
        for (int i = 0; i < GameSession.MaxItems; i++) if (Slot(i).Contains(mx, my)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = HitTest(e.X, e.Y);
        if (h != hover) { hover = h; Cursor = (S != null && h >= 0 && h < S.Items.Count) ? Cursors.Hand : Cursors.Default; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        int h = HitTest(e.X, e.Y);
        if (S != null && h >= 0 && h < S.Items.Count) SlotClicked?.Invoke(h);
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g); g.Clear(Theme.Bg);
        var s = S;
        if (s == null || Width < 120) return;
        Gfx.Frame(g, new RectangleF(0, 0, Width - 1, Height - 1), $"INVENTARIO  {s.Items.Count}/{GameSession.MaxItems}", Theme.Amber);
        using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center };
        for (int i = 0; i < GameSession.MaxItems; i++)
        {
            var r = Slot(i);
            using var path = Theme.Round(r, 6);
            if (i < s.Items.Count)
            {
                var it = s.Items[i];
                using (var b = new SolidBrush(i == hover ? Color.FromArgb(30, 62, 90) : Theme.Panel2)) g.FillPath(b, path);
                using (var pen = new Pen(i == hover ? it.Color : Theme.Line, 1.2f)) g.DrawPath(pen, path);
                var ic = new RectangleF(r.X + 6, r.Y + 6, 30, 30);
                using (var ib = new SolidBrush(Theme.A(it.Color, 70))) g.FillRectangle(ib, ic);
                using (var ip = new Pen(it.Color, 1.2f)) g.DrawRectangle(ip, ic.X, ic.Y, ic.Width, ic.Height);
                Gfx.TextC(g, ItemTag(it.Kind), Theme.Mono(8.5f, FontStyle.Bold), it.Color, ic);
                using var tb = new SolidBrush(Theme.Text);
                g.DrawString(it.Name, Theme.Body(8.5f, FontStyle.Bold), tb, new RectangleF(r.X + 42, r.Y, r.Width - 62, r.Height), sf);
                Gfx.Text(g, (i + 1).ToString(), Theme.Mono(8, FontStyle.Bold), Theme.Muted, r.Right - 14, r.Y + 3);
            }
            else
            {
                using var pen = new Pen(Color.FromArgb(34, 56, 78), 1f) { DashStyle = DashStyle.Dash };
                g.DrawPath(pen, path);
            }
        }
        string info = hover >= 0 && hover < s.Items.Count ? s.Items[hover].Description : "Clic o teclas 1-8 para usar un objeto.";
        using var ib2 = new SolidBrush(Theme.Muted);
        g.DrawString(info, Theme.Body(8.5f), ib2, new RectangleF(14, 34 + 4 * (SlotH + 8) + 2, Width - 28, 40));
    }
}

// ═════════════════════════════ MAPA 2D (vista cenital) ═════════════════════════════
/// <summary>
/// Mundo 2D de vista cenital: cada zona es una sala de 5×5 casillas con paredes y puertas, unidas por pasillos.
/// El cadete camina animado entre salas, la cámara lo sigue, la niebla oculta lo desconocido y hay un minimapa.
/// </summary>
internal sealed class WorldView : Control
{
    public GameSession? S { get; set; }
    public event Action<int, int>? CellClicked;

    const int P = 9; // casillas por zona (sala 7×7 con muros + 2 de pasillo)
    enum Tile { Void, Floor, Wall, Door, Corridor, Block }

    float t, camX, camY, posX, posY, fromX, fromY, toX, toY, moveT = 1f, ts = 44f;
    int lastRow = -1, lastCol = -1, faceX, faceY = 1, hr = -1, hc = -1;
    bool init, moving;
    readonly float[] du = new float[44], dv = new float[44], dsp = new float[44];
    readonly SolidBrush bA = new(Color.FromArgb(17, 31, 49)), bB = new(Color.FromArgb(14, 27, 43));
    readonly SolidBrush bWall = new(Color.FromArgb(32, 54, 80)), bTop = new(Color.FromArgb(70, 110, 148));
    readonly SolidBrush bLip = new(Color.FromArgb(16, 28, 44)), bBlock = new(Color.FromArgb(22, 16, 38)), bShade = new(Color.Black);
    readonly Pen pGrid = new(Color.FromArgb(22, 60, 90, 120), 1f), pBrick = new(Color.FromArgb(46, 8, 16, 28), 1f);

    public WorldView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        var rnd = new Random(21);
        for (int i = 0; i < du.Length; i++) { du[i] = (float)rnd.NextDouble(); dv[i] = (float)rnd.NextDouble(); dsp[i] = 0.01f + (float)rnd.NextDouble() * 0.03f; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { bA.Dispose(); bB.Dispose(); bWall.Dispose(); bTop.Dispose(); bLip.Dispose(); bBlock.Dispose(); bShade.Dispose(); pGrid.Dispose(); pBrick.Dispose(); }
        base.Dispose(disposing);
    }

    // ── Animación ──
    public void Tick(float dt)
    {
        var s = S;
        if (s == null) return;
        t += dt;
        if (!init)
        {
            posX = camX = toX = fromX = s.Col * P + 4.5f; posY = camY = toY = fromY = s.Row * P + 4.5f;
            lastRow = s.Row; lastCol = s.Col; init = true;
        }
        if (s.Row != lastRow || s.Col != lastCol)
        {
            fromX = posX; fromY = posY;
            toX = s.Col * P + 4.5f; toY = s.Row * P + 4.5f;
            if (s.Col != lastCol) { faceX = Math.Sign(s.Col - lastCol); faceY = 0; } else { faceX = 0; faceY = Math.Sign(s.Row - lastRow); }
            lastRow = s.Row; lastCol = s.Col;
            moveT = 0f; moving = true;
        }
        if (moving)
        {
            moveT += dt / 0.45f;
            float k = Math.Min(1f, moveT);
            k = k * k * (3f - 2f * k);
            posX = fromX + (toX - fromX) * k; posY = fromY + (toY - fromY) * k;
            if (moveT >= 1f) { moving = false; posX = toX; posY = toY; }
        }
        float f = Math.Min(1f, dt * 5f);
        camX += (posX - camX) * f; camY += (posY - camY) * f;
        for (int i = 0; i < dv.Length; i++) { dv[i] -= dsp[i] * dt; if (dv[i] < 0f) { dv[i] = 1f; du[i] = Random.Shared.NextSingle(); } }
        Invalidate();
    }

    // ── Geometría del mundo ──
    static bool Open(GameSession s, int r, int c) => r >= 0 && r < GameSession.N && c >= 0 && c < GameSession.N && s.Map[r, c].Type != Zone.Obstaculo;

    static float VisOf(Cell c) => c.Visited ? 1f : c.Revealed ? 0.55f : c.Type == Zone.Anomalia ? 0.4f : 0f;

    static Tile TileAt(GameSession s, int gx, int gy, out float vis)
    {
        vis = 0f;
        int n = GameSession.N;
        if (gx < 0 || gy < 0 || gx >= n * P || gy >= n * P) return Tile.Void;
        int zc = gx / P, zr = gy / P, lx = gx % P, ly = gy % P;
        var cell = s.Map[zr, zc];
        if (lx >= 1 && lx <= 7 && ly >= 1 && ly <= 7)
        {
            vis = VisOf(cell);
            if (vis <= 0f) return Tile.Void;
            if (cell.Type == Zone.Obstaculo) return Tile.Block;
            bool edge = lx == 1 || lx == 7 || ly == 1 || ly == 7;
            if (!edge) return Tile.Floor;
            if (ly == 1 && lx == 4 && Open(s, zr - 1, zc)) return Tile.Door;
            if (ly == 7 && lx == 4 && Open(s, zr + 1, zc)) return Tile.Door;
            if (lx == 1 && ly == 4 && Open(s, zr, zc - 1)) return Tile.Door;
            if (lx == 7 && ly == 4 && Open(s, zr, zc + 1)) return Tile.Door;
            return Tile.Wall;
        }
        if (lx == 8 || lx == 0)
        {
            int oc = lx == 8 ? zc + 1 : zc - 1;
            if (!Open(s, zr, zc) || !Open(s, zr, oc)) return Tile.Void;
            vis = Math.Max(VisOf(cell), VisOf(s.Map[zr, oc]));
            if (vis <= 0f) return Tile.Void;
            return ly == 4 ? Tile.Corridor : (ly == 3 || ly == 5) ? Tile.Wall : Tile.Void;
        }
        if (ly == 8 || ly == 0)
        {
            int orow = ly == 8 ? zr + 1 : zr - 1;
            if (!Open(s, zr, zc) || !Open(s, orow, zc)) return Tile.Void;
            vis = Math.Max(VisOf(cell), VisOf(s.Map[orow, zc]));
            if (vis <= 0f) return Tile.Void;
            return lx == 4 ? Tile.Corridor : (lx == 3 || lx == 5) ? Tile.Wall : Tile.Void;
        }
        return Tile.Void;
    }

    // ── Entrada ──
    bool HitZone(int mx, int my, out int zr, out int zc)
    {
        float gx = (mx - Width / 2f) / ts + camX, gy = (my - Height / 2f) / ts + camY;
        zc = (int)Math.Floor(gx / P); zr = (int)Math.Floor(gy / P);
        return zr >= 0 && zr < GameSession.N && zc >= 0 && zc < GameSession.N;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (HitZone(e.X, e.Y, out int r, out int c)) { hr = r; hc = c; }
        else { hr = -1; hc = -1; }
        bool adj = S != null && hr >= 0 && Math.Abs(hr - S.Row) + Math.Abs(hc - S.Col) == 1;
        Cursor = adj ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { hr = -1; hc = -1; base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (HitZone(e.X, e.Y, out int r, out int c)) CellClicked?.Invoke(r, c);
        base.OnMouseClick(e);
    }

    // ── Dibujo ──
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        g.Clear(Color.FromArgb(4, 7, 14));
        var s = S;
        if (s == null || !init || Width < 120 || Height < 120) return;
        ts = Math.Clamp(Math.Min(Width, Height) / 11f, 34f, 60f);
        float ox = Width / 2f - camX * ts, oy = Height / 2f - camY * ts;
        int gx0 = (int)Math.Floor(-ox / ts) - 1, gx1 = (int)Math.Ceiling((Width - ox) / ts) + 1;
        int gy0 = (int)Math.Floor(-oy / ts) - 1, gy1 = (int)Math.Ceiling((Height - oy) / ts) + 1;

        for (int gy = gy0; gy <= gy1; gy++)
            for (int gx = gx0; gx <= gx1; gx++)
            {
                var tile = TileAt(s, gx, gy, out float vis);
                if (tile == Tile.Void) continue;
                DrawTile(g, tile, ox + gx * ts, oy + gy * ts, ts, gx, gy, vis);
            }

        for (int zr = 0; zr < GameSession.N; zr++)
            for (int zc = 0; zc < GameSession.N; zc++)
            {
                var cell = s.Map[zr, zc];
                if (VisOf(cell) <= 0f) continue;
                float cx = ox + (zc * P + 4.5f) * ts, cy = oy + (zr * P + 4.5f) * ts;
                if (cx < -ts * 4 || cx > Width + ts * 4 || cy < -ts * 4 || cy > Height + ts * 4) continue;
                DrawZone(g, cell, zr, zc, cx, cy, ts);
            }

        if (s.Phase == GamePhase.Explore && !moving) DrawDoorArrows(g, s, ox, oy);
        DrawPlayer(g, ox + posX * ts, oy + posY * ts, ts);
        DrawDust(g);
        DrawVignette(g);
        DrawTargetArrow(g, s, ox, oy);
        DrawOverlay(g, s);
    }

    void DrawTile(Graphics g, Tile tile, float x, float y, float s, int gx, int gy, float vis)
    {
        float w = s + 1f;
        switch (tile)
        {
            case Tile.Floor:
            case Tile.Corridor:
            case Tile.Door:
                g.FillRectangle(((gx + gy) & 1) == 0 ? bA : bB, x, y, w, w);
                g.DrawRectangle(pGrid, x, y, s, s);
                if (tile == Tile.Door)
                {
                    using var br = new SolidBrush(Theme.A(Theme.Cyan, (int)(40 + 25 * Math.Sin(t * 3))));
                    g.FillRectangle(br, x + s * 0.1f, y + s * 0.1f, s * 0.8f, s * 0.8f);
                }
                else if (tile == Tile.Corridor)
                {
                    using var br = new SolidBrush(Theme.A(Theme.Cyan, 22));
                    g.FillEllipse(br, x + s * 0.42f, y + s * 0.42f, s * 0.16f, s * 0.16f);
                }
                break;
            case Tile.Wall:
                g.FillRectangle(bWall, x, y, w, w);
                g.FillRectangle(bTop, x, y, w, s * 0.16f);
                g.FillRectangle(bLip, x, y + s * 0.88f, w, s * 0.12f + 1f);
                g.DrawLine(pBrick, x, y + s * 0.52f, x + s, y + s * 0.52f);
                float bx = x + (((gy & 1) == 0) ? s * 0.3f : s * 0.7f);
                g.DrawLine(pBrick, bx, y + s * 0.16f, bx, y + s * 0.52f);
                g.DrawLine(pBrick, x + s * 0.5f, y + s * 0.52f, x + s * 0.5f, y + s * 0.88f);
                break;
            case Tile.Block:
                g.FillRectangle(bBlock, x, y, w, w);
                int h = (gx * 73856093) ^ (gy * 19349663);
                if ((h & 3) != 0)
                {
                    using var br = new SolidBrush(Theme.A(Theme.Violet, 28 + (int)(18 * Math.Sin(t * 4 + h))));
                    g.FillRectangle(br, x + ((h >> 3) & 7) * s * 0.08f, y + ((h >> 6) & 7) * s * 0.1f, s * 0.35f, s * 0.12f);
                }
                break;
        }
        if (vis < 1f)
        {
            bShade.Color = Color.FromArgb((int)((1f - vis) * 205), 3, 6, 12);
            g.FillRectangle(bShade, x, y, w, w);
        }
    }

    static RectangleF Rc(float cx, float cy, float w, float h) => new(cx - w / 2f, cy - h / 2f, w, h);

    static void SoftGlow(Graphics g, float cx, float cy, float rad, Color c, int maxAlpha)
    {
        for (int i = 6; i >= 1; i--)
        {
            float r = rad * i / 6f;
            using var b = new SolidBrush(Theme.A(c, maxAlpha / 6));
            g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
        }
    }

    void DrawZone(Graphics g, Cell cell, int zr, int zc, float cx, float cy, float s)
    {
        float a = cell.Visited ? 1f : 0.65f;
        bool done = cell.Resolved && cell.Type != Zone.Anomalia && cell.Type != Zone.Extraccion && cell.Type != Zone.Mercader;
        Color accent = cell.Type switch
        {
            Zone.Extraccion => Theme.Green, Zone.Anomalia => Theme.Violet, Zone.Cofre => Theme.Amber, Zone.Enemigo => Theme.Red,
            Zone.Trampa => Color.FromArgb(255, 140, 50), Zone.Registro => Theme.Cyan, Zone.Santuario => Theme.Green, Zone.Mercader => Theme.Amber,
            _ => Theme.Line,
        };
        if (cell.Type == Zone.Obstaculo) return;
        if (cell.Type != Zone.Vacio)
        {
            using var ring = new Pen(Theme.A(accent, (int)(done ? 28 : 80 * a)), 2f);
            g.DrawEllipse(ring, cx - s * 1.5f, cy - s * 1.5f, s * 3f, s * 3f);
            using var ring2 = new Pen(Theme.A(accent, (int)(done ? 16 : 44 * a)), 1f) { DashStyle = DashStyle.Dash };
            g.DrawEllipse(ring2, cx - s * 1.1f, cy - s * 1.1f, s * 2.2f, s * 2.2f);
        }
        switch (cell.Type)
        {
            case Zone.Extraccion:
                {
                    using var pen = new Pen(Theme.A(Theme.Green, 220), 2.5f);
                    g.DrawEllipse(pen, cx - s * 0.8f, cy - s * 0.8f, s * 1.6f, s * 1.6f);
                    Gfx.TextC(g, "E", Theme.Display(Math.Max(10f, s * 0.38f)), Theme.Green, Rc(cx, cy, s * 1.6f, s * 1.6f));
                    var beam = new RectangleF(cx - s * 0.5f, cy - s * 2.1f, s, s * 2f);
                    using var lb = new LinearGradientBrush(beam, Theme.A(Theme.Green, 0), Theme.A(Theme.Green, (int)(70 + 25 * Math.Sin(t * 3))), 90f);
                    g.FillRectangle(lb, beam);
                    break;
                }
            case Zone.Anomalia:
                {
                    float pulse = 1f + 0.08f * MathF.Sin(t * 3f);
                    SoftGlow(g, cx, cy, s * 2.1f * pulse, Theme.Violet, 90);
                    for (int k = 0; k < 4; k++)
                    {
                        float rad = s * (0.5f + k * 0.28f) * pulse;
                        using var pen = new Pen(Theme.A(k % 2 == 0 ? Theme.Violet : Theme.Cyan, 210 - k * 28), 2.2f);
                        g.DrawArc(pen, cx - rad, cy - rad, rad * 2, rad * 2, t * (k % 2 == 0 ? 110f : -80f) + k * 70f, 120f);
                    }
                    SoftGlow(g, cx, cy, s * 0.45f, Color.White, 150);
                    break;
                }
            case Zone.Cofre:
                {
                    float al = done ? 0.4f : 1f;
                    if (!done) SoftGlow(g, cx, cy, s * 1.0f, Theme.Amber, 70);
                    using var body = new SolidBrush(Theme.A(Color.FromArgb(150, 100, 30), (int)(255 * al)));
                    using var lid = new SolidBrush(Theme.A(Color.FromArgb(205, 150, 50), (int)(255 * al)));
                    using var band = new SolidBrush(Theme.A(Theme.Amber, (int)(255 * al)));
                    g.FillRectangle(body, cx - s * 0.5f, cy - s * 0.1f, s, s * 0.45f);
                    g.FillRectangle(lid, cx - s * 0.52f, cy - s * (done ? 0.38f : 0.3f), s * 1.04f, s * 0.26f);
                    g.FillRectangle(band, cx - s * 0.06f, cy - s * 0.12f, s * 0.12f, s * 0.3f);
                    break;
                }
            case Zone.Enemigo:
                {
                    if (done)
                    {
                        using var pen = new Pen(Color.FromArgb(70, 40, 40), 2f);
                        g.DrawLine(pen, cx - s * 0.4f, cy - s * 0.2f, cx + s * 0.4f, cy + s * 0.2f);
                        g.DrawLine(pen, cx + s * 0.3f, cy - s * 0.3f, cx - s * 0.2f, cy + s * 0.3f);
                        break;
                    }
                    float bob = MathF.Sin(t * 2.4f + zr + zc) * s * 0.08f;
                    SoftGlow(g, cx, cy + bob, s * 0.9f, Theme.Red, 80);
                    using var hull = new SolidBrush(Color.FromArgb(70, 24, 36));
                    using var edge = new Pen(Theme.Red, 2f);
                    g.FillEllipse(hull, cx - s * 0.38f, cy - s * 0.38f + bob, s * 0.76f, s * 0.76f);
                    g.DrawEllipse(edge, cx - s * 0.38f, cy - s * 0.38f + bob, s * 0.76f, s * 0.76f);
                    using var eye = new SolidBrush(Color.FromArgb(255, 70, 80));
                    g.FillEllipse(eye, cx - s * 0.12f + MathF.Sin(t * 1.7f) * s * 0.08f, cy - s * 0.12f + bob, s * 0.24f, s * 0.24f);
                    break;
                }
            case Zone.Trampa:
                {
                    if (done) break;
                    for (int k = 0; k < 5; k++)
                    {
                        float jx = MathF.Sin(t * 9f + k * 2f) * s * 0.35f, jy = MathF.Cos(t * 7f + k * 3f) * s * 0.3f;
                        using var b = new SolidBrush(Theme.A(k % 2 == 0 ? Color.FromArgb(255, 140, 50) : Color.FromArgb(255, 60, 160), 130));
                        g.FillRectangle(b, cx + jx - s * 0.2f, cy + jy, s * 0.4f, s * 0.08f);
                    }
                    break;
                }
            case Zone.Registro:
                {
                    float al = done ? 0.35f : 1f;
                    using var baseB = new SolidBrush(Color.FromArgb(40, 70, 96));
                    g.FillRectangle(baseB, cx - s * 0.3f, cy + s * 0.1f, s * 0.6f, s * 0.25f);
                    float bob = MathF.Sin(t * 2f) * s * 0.05f;
                    var panel = new RectangleF(cx - s * 0.38f, cy - s * 0.5f + bob, s * 0.76f, s * 0.5f);
                    using var pb = new SolidBrush(Theme.A(Theme.Cyan, (int)(70 * al)));
                    using var pp = new Pen(Theme.A(Theme.Cyan, (int)(230 * al)), 1.5f);
                    g.FillRectangle(pb, panel); g.DrawRectangle(pp, panel.X, panel.Y, panel.Width, panel.Height);
                    for (int k = 0; k < 3; k++) g.DrawLine(pp, panel.X + 5, panel.Y + 8 + k * s * 0.12f, panel.Right - 5 - (k == 2 ? s * 0.2f : 0), panel.Y + 8 + k * s * 0.12f);
                    break;
                }
            case Zone.Santuario:
                {
                    float al = cell.Resolved ? 0.6f : 1f;
                    SoftGlow(g, cx, cy, s * 1.2f, Theme.Green, (int)(80 * al));
                    var pts = new[] { new PointF(cx, cy - s * 0.6f), new PointF(cx + s * 0.28f, cy - s * 0.05f), new PointF(cx, cy + s * 0.4f), new PointF(cx - s * 0.28f, cy - s * 0.05f) };
                    using var cb = new SolidBrush(Theme.A(Theme.Green, (int)(150 * al)));
                    using var cp = new Pen(Theme.A(Color.White, (int)(200 * al)), 1.5f);
                    g.FillPolygon(cb, pts); g.DrawPolygon(cp, pts);
                    break;
                }
            case Zone.Mercader:
                {
                    using var counter = new SolidBrush(Color.FromArgb(120, 84, 34));
                    g.FillRectangle(counter, cx - s * 0.65f, cy, s * 1.3f, s * 0.35f);
                    for (int k = 0; k < 5; k++)
                    {
                        using var aw = new SolidBrush(k % 2 == 0 ? Theme.Amber : Theme.Red);
                        g.FillRectangle(aw, cx - s * 0.65f + k * s * 0.26f, cy - s * 0.35f, s * 0.26f, s * 0.3f);
                    }
                    using var head = new SolidBrush(Color.FromArgb(190, 170, 150));
                    g.FillEllipse(head, cx - s * 0.12f, cy - s * 0.02f, s * 0.24f, s * 0.24f);
                    Gfx.TextC(g, "$", Theme.Display(Math.Max(9f, s * 0.3f)), Theme.Amber, Rc(cx, cy - s * 0.65f, s * 0.6f, s * 0.4f));
                    break;
                }
            default:
                {
                    int h = (zr * 31 + zc * 17) & 7;
                    using var b = new SolidBrush(Color.FromArgb(46, 70, 92));
                    g.FillRectangle(b, cx - s * 1.3f + h * s * 0.1f, cy + s * 0.9f - h * s * 0.05f, s * 0.22f, s * 0.14f);
                    g.FillRectangle(b, cx + s * 0.9f - h * s * 0.08f, cy - s * 1.2f + h * s * 0.06f, s * 0.16f, s * 0.2f);
                    break;
                }
        }
    }

    void DrawDoorArrows(Graphics g, GameSession s, float ox, float oy)
    {
        var dirs = new (int dr, int dc, string key)[] { (-1, 0, "W"), (1, 0, "S"), (0, -1, "A"), (0, 1, "D") };
        foreach (var d in dirs)
        {
            int nr = s.Row + d.dr, nc = s.Col + d.dc;
            if (!Open(s, nr, nc)) continue;
            float gx = s.Col * P + 4 + d.dc * 4 + 0.5f, gy = s.Row * P + 4 + d.dr * 4 + 0.5f;
            float x = ox + gx * ts, y = oy + gy * ts;
            bool hot = hr == nr && hc == nc;
            float push = MathF.Sin(t * 5f) * ts * 0.06f + ts * 0.26f;
            float ax = x + d.dc * push, ay = y + d.dr * push, sz = ts * 0.2f;
            PointF tip = new(ax + d.dc * sz, ay + d.dr * sz);
            PointF b1 = new(ax - d.dc * sz * 0.2f - d.dr * sz, ay - d.dr * sz * 0.2f + d.dc * sz);
            PointF b2 = new(ax - d.dc * sz * 0.2f + d.dr * sz, ay - d.dr * sz * 0.2f - d.dc * sz);
            using (var b = new SolidBrush(Theme.A(Theme.Cyan, hot ? 255 : 170))) g.FillPolygon(b, new[] { tip, b1, b2 });
            var badge = Rc(x - d.dc * ts * 0.18f, y - d.dr * ts * 0.18f, ts * 0.34f, ts * 0.34f);
            using (var bb = new SolidBrush(Color.FromArgb(10, 28, 44))) g.FillEllipse(bb, badge);
            using (var bp = new Pen(Theme.A(Theme.Cyan, hot ? 255 : 150), 1.2f)) g.DrawEllipse(bp, badge);
            Gfx.TextC(g, d.key, Theme.Mono(8.5f, FontStyle.Bold), Theme.Cyan, badge);
        }
    }

    void DrawPlayer(Graphics g, float x, float y, float s)
    {
        float bob = moving ? MathF.Sin(moveT * MathF.PI * 7f) * s * 0.05f : MathF.Sin(t * 2f) * s * 0.02f;
        y += bob;
        using (var sh = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillEllipse(sh, x - s * 0.34f, y + s * 0.18f, s * 0.68f, s * 0.2f);
        SoftGlow(g, x, y, s * 0.95f, Theme.Cyan, 60);
        float fx = faceX, fy = faceY;
        using (var pack = new SolidBrush(Color.FromArgb(40, 70, 100)))
            g.FillRectangle(pack, x - fx * s * 0.28f - s * 0.12f, y - fy * s * 0.14f - s * 0.12f, s * 0.24f, s * 0.26f);
        var body = new RectangleF(x - s * 0.24f, y - s * 0.12f, s * 0.48f, s * 0.46f);
        Gfx.FillGrad(g, body, Color.FromArgb(120, 160, 200), Color.FromArgb(50, 85, 125), s * 0.16f);
        using (var chest = new SolidBrush(Theme.Cyan)) g.FillRectangle(chest, x - s * 0.05f, y + s * 0.06f, s * 0.1f, s * 0.1f);
        var head = new RectangleF(x - s * 0.2f, y - s * 0.42f, s * 0.4f, s * 0.4f);
        using (var hb = new SolidBrush(Color.FromArgb(200, 220, 238))) g.FillEllipse(hb, head);
        using (var hp = new Pen(Color.FromArgb(90, 130, 170), 1.5f)) g.DrawEllipse(hp, head);
        var visor = Rc(x + fx * s * 0.08f, y - s * 0.22f + fy * s * 0.05f, s * 0.26f, s * 0.14f);
        using (var vb = new SolidBrush(Theme.Cyan)) g.FillEllipse(vb, visor);
    }

    void DrawDust(Graphics g)
    {
        for (int i = 0; i < du.Length; i++)
        {
            using var b = new SolidBrush(Theme.A(Theme.Cyan, 30 + (i % 4) * 14));
            float sz = 1.5f + (i % 3);
            g.FillEllipse(b, du[i] * Width + MathF.Sin(t + i) * 8f, dv[i] * Height, sz, sz);
        }
    }

    void DrawVignette(Graphics g)
    {
        using var gp = new GraphicsPath();
        gp.AddRectangle(new Rectangle(0, 0, Width, Height));
        using var vg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(0, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(200, 2, 4, 10) } };
        vg.FocusScales = new PointF(0.35f, 0.35f);
        g.FillRectangle(vg, 0, 0, Width, Height);
    }

    void DrawTargetArrow(Graphics g, GameSession s, float ox, float oy)
    {
        if (s.Phase != GamePhase.Explore || s.Done[3]) return;
        int tr = s.Done[2] ? 0 : GameSession.N - 1, tc = s.Done[2] ? 0 : GameSession.N - 1;
        Color col = s.Done[2] ? Theme.Green : Theme.Violet;
        float tx = ox + (tc * P + 4.5f) * ts, ty = oy + (tr * P + 4.5f) * ts;
        if (tx > 40 && tx < Width - 40 && ty > 40 && ty < Height - 40) return;
        float dx = tx - Width / 2f, dy = ty - Height / 2f;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1f) return;
        float ux = dx / len, uy = dy / len;
        float rx = Width / 2f - 70f, ry = Height / 2f - 70f;
        float k = 1f / MathF.Sqrt(ux * ux / (rx * rx) + uy * uy / (ry * ry));
        float ax = Width / 2f + ux * k, ay = Height / 2f + uy * k;
        PointF tip = new(ax + ux * 16, ay + uy * 16);
        PointF b1 = new(ax - ux * 6 - uy * 12, ay - uy * 6 + ux * 12);
        PointF b2 = new(ax - ux * 6 + uy * 12, ay - uy * 6 - ux * 12);
        SoftGlow(g, ax, ay, 26f, col, 80);
        using (var b = new SolidBrush(col)) g.FillPolygon(b, new[] { tip, b1, b2 });
        string label = (s.Done[2] ? "EXTRACCIÓN " : "ANOMALÍA ") + (Math.Abs(tr - s.Row) + Math.Abs(tc - s.Col));
        var f = Theme.Body(8.5f, FontStyle.Bold);
        var sz = g.MeasureString(label, f);
        Gfx.Text(g, label, f, col, Math.Clamp(ax - sz.Width / 2f, 6, Width - sz.Width - 6), Math.Clamp(ay + 18, 6, Height - 20));
    }

    void DrawOverlay(Graphics g, GameSession s)
    {
        var cell = s.At(s.Row, s.Col);
        string title = $"ZONA ({s.Row},{s.Col})  ·  {GameSession.ZoneName(cell.Type).ToUpperInvariant()}";
        using (var bg = new SolidBrush(Color.FromArgb(150, 5, 12, 22))) g.FillRectangle(bg, 12, 12, 440, 52);
        Gfx.Text(g, title, Theme.Display(12), Theme.Cyan, 22, 17);
        Gfx.Text(g, s.Hint, Theme.Body(9), Theme.Muted, 22, 41);

        string tip = "WASD / flechas / clic para moverte";
        if (hr >= 0)
        {
            var hc2 = s.At(hr, hc);
            tip = VisOf(hc2) > 0f ? $"({hr},{hc})  {GameSession.ZoneName(hc2.Type)}" : $"({hr},{hc})  Zona desconocida";
        }
        using (var bg = new SolidBrush(Color.FromArgb(150, 5, 12, 22))) g.FillRectangle(bg, 12, Height - 38, 420, 26);
        Gfx.Text(g, tip, Theme.Body(9), Theme.Text, 22, Height - 34);
        DrawMiniMap(g, s);
    }

    void DrawMiniMap(Graphics g, GameSession s)
    {
        int n = GameSession.N, cs = 15, gap = 2, pad = 10;
        float size = n * (cs + gap) + pad * 2 - gap;
        var box = new RectangleF(Width - size - 14, 14, size, size + 16);
        using (var bg = new SolidBrush(Color.FromArgb(190, 6, 14, 26))) g.FillRectangle(bg, box);
        using (var pen = new Pen(Theme.A(Theme.Cyan, 120), 1f)) g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
        Gfx.Text(g, "SECTOR", Theme.Body(7, FontStyle.Bold), Theme.Cyan, box.X + 8, box.Y + 3);
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                var cell = s.Map[r, c];
                var rect = new RectangleF(box.X + pad + c * (cs + gap), box.Y + 16 + r * (cs + gap) - 4, cs, cs);
                Color col;
                if (r == s.Row && c == s.Col) col = Theme.Cyan;
                else if (cell.Type == Zone.Anomalia) col = Theme.A(Theme.Violet, 150 + (int)(80 * Math.Sin(t * 4)));
                else if (cell.Type == Zone.Extraccion) col = Theme.Green;
                else if (cell.Visited) col = cell.Type == Zone.Obstaculo ? Color.FromArgb(60, 40, 90) : Color.FromArgb(60, 110, 140);
                else if (cell.Revealed) col = cell.Type == Zone.Obstaculo ? Color.FromArgb(40, 28, 64) : Color.FromArgb(30, 54, 76);
                else col = Color.FromArgb(14, 24, 38);
                using var b = new SolidBrush(col);
                g.FillRectangle(b, rect);
                if (r == s.Row && c == s.Col)
                {
                    using var p2 = new Pen(Color.White, 1.5f);
                    g.DrawRectangle(p2, rect.X, rect.Y, rect.Width, rect.Height);
                }
            }
    }
}

// ═════════════════════════════ Escena de combate ═════════════════════════════
internal sealed class CombatView : Control
{
    public GameSession? S { get; set; }

    sealed class Floater { public float X, Y, Age, Size; public string Text = ""; public Color Color; }
    readonly List<Floater> floaters = new();
    readonly float[] starX = new float[60], starY = new float[60];
    float t, shakeE, shakeP, flashRed, flashWhite;
    readonly Random rng = new();

    public CombatView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        for (int i = 0; i < starX.Length; i++) { starX[i] = rng.NextSingle(); starY[i] = rng.NextSingle() * 0.62f; }
    }

    PointF EnemyPos => new(Width * 0.70f, Height * 0.50f);
    PointF PlayerPos => new(Width * 0.22f, Height * 0.60f);
    float Sz => Math.Max(90f, Math.Min(Height * 0.46f, Width * 0.27f));

    public void OnFx(bool onPlayer, FxKind kind, string text)
    {
        var f = new Floater { Text = text, Size = kind == FxKind.Crit ? 22 : 16 };
        f.Color = kind switch
        {
            FxKind.Damage => onPlayer ? Theme.Red : Color.White,
            FxKind.Crit => Theme.Amber,
            FxKind.Dodge => Theme.Cyan,
            FxKind.Block => Color.FromArgb(120, 170, 255),
            FxKind.Heal => Theme.Green,
            _ => Theme.Muted,
        };
        var p = onPlayer ? PlayerPos : EnemyPos;
        f.X = p.X + rng.Next(-30, 30); f.Y = p.Y - Sz * 0.4f;
        floaters.Add(f);
        if (kind == FxKind.Damage || kind == FxKind.Crit)
        {
            if (onPlayer) { shakeP = 0.35f; flashRed = 0.5f; }
            else { shakeE = 0.35f; flashWhite = kind == FxKind.Crit ? 0.4f : 0.2f; }
        }
    }

    public void Tick(float dt)
    {
        t += dt;
        shakeE = Math.Max(0, shakeE - dt); shakeP = Math.Max(0, shakeP - dt);
        flashRed = Math.Max(0, flashRed - dt); flashWhite = Math.Max(0, flashWhite - dt);
        for (int i = floaters.Count - 1; i >= 0; i--)
        {
            floaters[i].Age += dt; floaters[i].Y -= 42f * dt;
            if (floaters[i].Age > 1.3f) floaters.RemoveAt(i);
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        var r = ClientRectangle;
        if (r.Width < 240 || r.Height < 240) return;
        DrawBackground(g, r);
        var s = S; var foe = s?.Foe;
        if (s == null || foe == null) return;
        float sz = Sz; var ep = EnemyPos; var pp = PlayerPos;

        Color aura = foe.Kind == EnemyKind.Guardian ? Theme.Violet : foe.Kind == EnemyKind.Robot ? Theme.Cyan : foe.Kind == EnemyKind.Espectro ? Theme.Cyan : Color.FromArgb(200, 60, 160);
        for (int i = 6; i >= 1; i--)
        {
            float rad = sz * 0.95f * i / 6f;
            using var b = new SolidBrush(Theme.A(aura, 12));
            g.FillEllipse(b, ep.X - rad, ep.Y - rad, rad * 2, rad * 2);
        }
        float ex = ep.X + MathF.Sin(t * 70f) * shakeE * 14f;
        switch (foe.Kind)
        {
            case EnemyKind.Criatura: Creature(g, ex, ep.Y, sz); break;
            case EnemyKind.Robot: Robot(g, ex, ep.Y, sz); break;
            case EnemyKind.Espectro: Ghost(g, ex, ep.Y, sz); break;
            default: Guardian(g, ex, ep.Y, sz, foe.Phase2); break;
        }
        if (flashWhite > 0)
        {
            using var b = new SolidBrush(Color.FromArgb((int)(Math.Min(1f, flashWhite * 2f) * 120), 255, 255, 255));
            g.FillEllipse(b, ex - sz * 0.4f, ep.Y - sz * 0.4f, sz * 0.8f, sz * 0.8f);
        }
        Cadet(g, s, pp.X + MathF.Sin(t * 70f) * shakeP * 12f, pp.Y, sz * 0.62f);
        EnemyPanel(g, foe, s);

        string tip = s.Phase == GamePhase.Combat ? "TU TURNO  ·  elige una acción" : "";
        Gfx.TextC(g, tip, Theme.Body(10, FontStyle.Bold), Theme.A(Theme.Cyan, (int)(150 + 80 * Math.Sin(t * 3))), new RectangleF(0, Height - 40, Width, 28));

        foreach (var f in floaters)
        {
            float k = Math.Clamp(1f - f.Age / 1.3f, 0f, 1f);
            var font = Theme.Display(f.Size);
            Gfx.Text(g, f.Text, font, Color.FromArgb((int)(200 * k), 0, 0, 0), f.X + 2, f.Y + 2);
            Gfx.Text(g, f.Text, font, Color.FromArgb((int)(255 * k), f.Color), f.X, f.Y);
        }
        if (flashRed > 0)
        {
            using var b = new SolidBrush(Color.FromArgb((int)(Math.Min(1f, flashRed * 2f) * 90), 255, 30, 50));
            g.FillRectangle(b, r);
        }
    }

    void DrawBackground(Graphics g, Rectangle r)
    {
        using (var br = new LinearGradientBrush(r, Color.FromArgb(6, 8, 22), Color.FromArgb(22, 12, 42), 90f)) g.FillRectangle(br, r);
        for (int i = 0; i < starX.Length; i++)
        {
            using var b = new SolidBrush(Color.FromArgb(60 + (int)(60 * Math.Sin(t * 2 + i)), 200, 220, 255));
            g.FillRectangle(b, starX[i] * r.Width, starY[i] * r.Height, 2, 2);
        }
        float hy = r.Height * 0.66f;
        using (var fb = new LinearGradientBrush(new RectangleF(0, hy, r.Width, r.Height - hy), Color.FromArgb(18, 36, 58), Color.FromArgb(6, 12, 22), 90f))
            g.FillRectangle(fb, 0, hy, r.Width, r.Height - hy);
        using var pen = new Pen(Theme.A(Theme.Cyan, 38), 1f);
        g.DrawLine(pen, 0, hy, r.Width, hy);
        for (int i = -14; i <= 14; i++) g.DrawLine(pen, r.Width / 2f + i * r.Width * 0.025f, hy, r.Width / 2f + i * r.Width * 0.16f, r.Height);
        for (int j = 1; j <= 7; j++) { float p = j / 7f; float y = hy + (r.Height - hy) * p * p; g.DrawLine(pen, 0, y, r.Width, y); }
    }

    static (string text, Color color) IntentInfo(Enemy e)
    {
        if (e.Stunned) return ("ATURDIDO · perderá su turno", Theme.Green);
        return e.Intent switch
        {
            EnemyIntent.Golpe => ("GOLPE · daño normal", Theme.Red),
            EnemyIntent.Carga => ("CARGA PESADA · ¡defiéndete!", Color.FromArgb(255, 140, 50)),
            EnemyIntent.Guardia => ("GUARDIA · tu daño a la mitad", Color.FromArgb(120, 170, 255)),
            _ => ("DRENAJE · baja tu estabilidad", Theme.Violet),
        };
    }

    void EnemyPanel(Graphics g, Enemy foe, GameSession s)
    {
        float w = Math.Max(320f, Width * 0.5f), x = Width - w - 16, y = 14;
        var rect = new RectangleF(x, y, w, 108);
        Gfx.Frame(g, rect, foe.Name.ToUpperInvariant(), Theme.Red);
        Gfx.Bar(g, new RectangleF(x + 14, y + 32, w - 28, 14), (float)foe.Hp / foe.MaxHp, Theme.Red);
        string hp = foe.Analyzed ? $"HP {foe.Hp}/{foe.MaxHp}   ATAQUE {foe.Atk}" : "HP ???   ATAQUE ???   (usa ANALIZAR)";
        Gfx.Text(g, hp, Theme.Body(8.5f, FontStyle.Bold), Theme.Muted, x + 14, y + 52);
        if (foe.Analyzed)
        {
            var (txt, col) = IntentInfo(foe);
            Gfx.Text(g, "INTENCIÓN", Theme.Body(7.5f, FontStyle.Bold), Theme.Muted, x + 14, y + 72);
            Gfx.Text(g, txt, Theme.Body(10, FontStyle.Bold), col, x + 14, y + 84);
        }
        else Gfx.Text(g, "INTENCIÓN: ???", Theme.Body(10, FontStyle.Bold), Theme.Muted, x + 14, y + 80);
    }

    // ── Sprites ──
    static RectangleF Rc(float cx, float cy, float w, float h) => new(cx - w / 2f, cy - h / 2f, w, h);

    void Creature(Graphics g, float cx, float cy, float s)
    {
        cy += MathF.Sin(t * 2.2f) * s * 0.03f;
        PointF P(float ang, float k) => new(cx + MathF.Cos(ang) * s * 0.42f * k, cy + MathF.Sin(ang) * s * 0.38f * k);
        using (var sp = new SolidBrush(Color.FromArgb(150, 60, 190)))
            for (int i = 0; i < 7; i++)
            {
                float a0 = MathF.PI * 1.05f + i * (MathF.PI * 0.9f / 6f);
                g.FillPolygon(sp, new[] { P(a0 - 0.12f, 1f), P(a0, 1.38f + 0.05f * MathF.Sin(t * 3 + i)), P(a0 + 0.12f, 1f) });
            }
        var body = Rc(cx, cy, s * 0.84f, s * 0.76f);
        using (var br = new LinearGradientBrush(body, Color.FromArgb(120, 44, 180), Color.FromArgb(46, 10, 90), 90f)) g.FillEllipse(br, body);
        using (var pen = new Pen(Color.FromArgb(200, 120, 255), 2f)) g.DrawEllipse(pen, body);
        float blink = (t % 3f) > 2.85f ? 0.15f : 1f;
        using (var eye = new SolidBrush(Theme.Amber))
        {
            g.FillEllipse(eye, cx - s * 0.22f, cy - s * 0.12f, s * 0.14f, s * 0.14f * blink);
            g.FillEllipse(eye, cx + s * 0.08f, cy - s * 0.12f, s * 0.14f, s * 0.14f * blink);
        }
        using (var mp = new Pen(Color.FromArgb(230, 230, 255), 2f))
        {
            var zig = new PointF[9];
            for (int i = 0; i < 9; i++) zig[i] = new PointF(cx - s * 0.24f + i * s * 0.06f, cy + s * 0.16f + (i % 2 == 0 ? 0 : s * 0.07f));
            g.DrawLines(mp, zig);
        }
    }

    void Robot(Graphics g, float cx, float cy, float s)
    {
        cy += MathF.Sin(t * 1.6f) * s * 0.02f;
        using (var leg = new SolidBrush(Color.FromArgb(50, 62, 78)))
        {
            g.FillRectangle(leg, cx - s * 0.26f, cy + s * 0.22f, s * 0.14f, s * 0.26f);
            g.FillRectangle(leg, cx + s * 0.12f, cy + s * 0.22f, s * 0.14f, s * 0.26f);
        }
        Gfx.FillGrad(g, Rc(cx, cy + s * 0.02f, s * 0.6f, s * 0.46f), Color.FromArgb(120, 140, 160), Color.FromArgb(46, 60, 76), s * 0.06f);
        using (var arm = new SolidBrush(Color.FromArgb(70, 84, 100)))
        {
            g.FillRectangle(arm, cx - s * 0.42f, cy - s * 0.12f, s * 0.1f, s * 0.36f);
            g.FillRectangle(arm, cx + s * 0.32f, cy - s * 0.12f, s * 0.1f, s * 0.36f);
        }
        var head = Rc(cx, cy - s * 0.32f, s * 0.38f, s * 0.24f);
        Gfx.FillGrad(g, head, Color.FromArgb(130, 150, 170), Color.FromArgb(60, 74, 90), s * 0.05f);
        var slit = Rc(cx, cy - s * 0.32f, s * 0.3f, s * 0.07f);
        using (var sb = new SolidBrush(Color.FromArgb(10, 12, 20))) g.FillRectangle(sb, slit);
        float ex = cx + MathF.Sin(t * 2f) * s * 0.1f;
        using (var eb = new SolidBrush(Color.FromArgb(255, 60, 70))) g.FillEllipse(eb, ex - s * 0.04f, cy - s * 0.32f - s * 0.04f, s * 0.08f, s * 0.08f);
        using (var ap = new Pen(Color.FromArgb(120, 130, 150), 2f)) g.DrawLine(ap, cx, cy - s * 0.44f, cx, cy - s * 0.56f);
        using (var ab = new SolidBrush(Color.FromArgb((int)(140 + 100 * Math.Sin(t * 5)), 255, 60, 70))) g.FillEllipse(ab, cx - s * 0.03f, cy - s * 0.6f, s * 0.06f, s * 0.06f);
        using (var chest = new SolidBrush(Theme.Cyan)) g.FillRectangle(chest, cx - s * 0.08f, cy - s * 0.02f, s * 0.16f, s * 0.06f);
    }

    void Ghost(Graphics g, float cx, float cy, float s)
    {
        cy += MathF.Sin(t * 2.6f) * s * 0.05f;
        var pts = new List<PointF>();
        float rad = s * 0.35f, topY = cy - s * 0.1f;
        for (int i = 0; i <= 20; i++)
        {
            float a = MathF.PI + i * MathF.PI / 20f;
            pts.Add(new PointF(cx + MathF.Cos(a) * rad, topY + MathF.Sin(a) * rad));
        }
        for (int i = 0; i <= 8; i++)
        {
            float x = cx + rad - i * (2f * rad / 8f);
            float y = cy + s * 0.36f + (i % 2 == 0 ? 0 : s * 0.08f) + MathF.Sin(t * 4f + i) * s * 0.02f;
            pts.Add(new PointF(x, y));
        }
        using (var b = new SolidBrush(Color.FromArgb(120, 48, 210, 238))) g.FillPolygon(b, pts.ToArray());
        using (var p = new Pen(Color.FromArgb(220, 150, 240, 255), 2f)) g.DrawPolygon(p, pts.ToArray());
        using (var eb = new SolidBrush(Color.FromArgb(10, 20, 40)))
        {
            g.FillEllipse(eb, cx - s * 0.17f, cy - s * 0.12f, s * 0.12f, s * 0.16f);
            g.FillEllipse(eb, cx + s * 0.05f, cy - s * 0.12f, s * 0.12f, s * 0.16f);
            g.FillEllipse(eb, cx - s * 0.05f, cy + s * 0.1f, s * 0.1f, s * 0.12f);
        }
    }

    void Guardian(Graphics g, float cx, float cy, float s, bool phase2)
    {
        cy += MathF.Sin(t * 1.8f) * s * 0.03f;
        Color main = phase2 ? Theme.Red : Theme.Violet;
        float pulse = 1f + 0.1f * MathF.Sin(t * (phase2 ? 7f : 3.5f));
        var pts = new[]
        {
            new PointF(cx, cy - s * 0.55f), new PointF(cx + s * 0.28f, cy - s * 0.1f), new PointF(cx + s * 0.18f, cy + s * 0.5f),
            new PointF(cx - s * 0.18f, cy + s * 0.5f), new PointF(cx - s * 0.28f, cy - s * 0.1f),
        };
        using (var br = new LinearGradientBrush(new RectangleF(cx - s * 0.3f, cy - s * 0.55f, s * 0.6f, s * 1.05f), Gfx.Shade(main, 30), Color.FromArgb(24, 10, 50), 90f)) g.FillPolygon(br, pts);
        using (var pen = new Pen(Theme.A(Color.White, 200), 2f)) g.DrawPolygon(pen, pts);
        using (var fp = new Pen(Theme.A(Color.White, 70), 1f))
        {
            g.DrawLine(fp, cx, cy - s * 0.55f, cx, cy + s * 0.5f);
            g.DrawLine(fp, cx - s * 0.28f, cy - s * 0.1f, cx + s * 0.18f, cy + s * 0.5f);
            g.DrawLine(fp, cx + s * 0.28f, cy - s * 0.1f, cx - s * 0.18f, cy + s * 0.5f);
        }
        for (int i = 6; i >= 1; i--)
        {
            float r = s * 0.2f * pulse * i / 6f;
            using var cb = new SolidBrush(Color.FromArgb(34, 255, 235, 190));
            g.FillEllipse(cb, cx - r, cy - r, r * 2, r * 2);
        }
        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(t * (phase2 ? 70f : 40f));
        using (var rp = new Pen(Theme.A(Theme.Amber, 200), 2.5f)) g.DrawEllipse(rp, -s * 0.5f, -s * 0.14f, s, s * 0.28f);
        g.RotateTransform(70f);
        using (var rp2 = new Pen(Theme.A(main, 200), 2f)) g.DrawEllipse(rp2, -s * 0.46f, -s * 0.12f, s * 0.92f, s * 0.24f);
        g.Restore(st);
    }

    void Cadet(Graphics g, GameSession s, float cx, float cy, float sz)
    {
        float bob = MathF.Sin(t * 2f) * sz * 0.015f;
        float top = cy - sz * 0.5f + bob;
        using (var sh = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillEllipse(sh, cx - sz * 0.3f, cy + sz * 0.48f, sz * 0.6f, sz * 0.1f);
        if (s.Shield > 0 || s.Defending || s.Evading)
        {
            float a = s.Defending ? 85 : 42;
            float d = sz * 1.15f;
            var bub = Rc(cx, cy, d, d);
            using (var bb = new SolidBrush(Color.FromArgb((int)(a + 14 * Math.Sin(t * 4)), 90, 170, 255))) g.FillEllipse(bb, bub);
            using (var bp = new Pen(Color.FromArgb(150, s.Evading ? Theme.Cyan : Color.FromArgb(120, 180, 255)), 1.5f) { DashStyle = s.Evading ? DashStyle.Dash : DashStyle.Solid }) g.DrawEllipse(bp, bub);
        }
        using (var leg = new SolidBrush(Color.FromArgb(30, 50, 80)))
        {
            g.FillRectangle(leg, cx - sz * 0.17f, cy + sz * 0.12f, sz * 0.14f, sz * 0.38f);
            g.FillRectangle(leg, cx + sz * 0.03f, cy + sz * 0.12f, sz * 0.14f, sz * 0.38f);
        }
        Gfx.FillGrad(g, new RectangleF(cx - sz * 0.22f, top + sz * 0.30f, sz * 0.44f, sz * 0.42f), Color.FromArgb(80, 120, 165), Color.FromArgb(32, 58, 92), sz * 0.06f);
        using (var chest = new SolidBrush(Theme.Cyan)) g.FillEllipse(chest, cx - sz * 0.04f, top + sz * 0.42f, sz * 0.08f, sz * 0.1f);
        using (var gun = new Pen(Color.FromArgb(150, 170, 190), 5f)) g.DrawLine(gun, cx + sz * 0.12f, top + sz * 0.45f, cx + sz * 0.5f, top + sz * 0.4f);
        using (var tip = new SolidBrush(Theme.A(Theme.Cyan, 200))) g.FillEllipse(tip, cx + sz * 0.46f, top + sz * 0.36f, sz * 0.08f, sz * 0.08f);
        var head = new RectangleF(cx - sz * 0.15f, top + sz * 0.08f, sz * 0.3f, sz * 0.3f);
        Gfx.FillGrad(g, head, Color.FromArgb(200, 220, 238), Color.FromArgb(100, 130, 160), sz * 0.14f);
        var vis = new RectangleF(cx - sz * 0.02f, top + sz * 0.16f, sz * 0.15f, sz * 0.1f);
        using (var vb = new SolidBrush(Theme.Cyan)) g.FillEllipse(vb, vis);
        float bw = sz * 0.9f;
        Gfx.Bar(g, new RectangleF(cx - bw / 2, cy + sz * 0.62f, bw, 9), (float)s.Energy / s.MaxEnergy, Theme.Cyan);
        Gfx.TextC(g, $"{s.Energy}/{s.MaxEnergy}", Theme.Body(8, FontStyle.Bold), Theme.Text, new RectangleF(cx - bw / 2, cy + sz * 0.62f + 10, bw, 16));
    }
}

// ══════════════════════════════════════════════════════════════════════
// Dialogs
// ══════════════════════════════════════════════════════════════════════
internal sealed class DialogRow
{
    public string Title = "";
    public string Sub = "";
    public string Right = "";
    public Color Color = Theme.Cyan;
    public bool Enabled = true;
}

/// <summary>Diálogo de lista (tienda del mercader, elección de mejora de nivel).</summary>
internal sealed class NexusDialog : Form
{
    readonly Func<List<DialogRow>> rowsFn;
    readonly Func<int, string>? onAction;
    readonly bool closeAfter, allowCancel;
    readonly ListBox list = new();
    readonly NexusButton bAction = new(), bClose = new();
    readonly string title, subtitle;
    List<DialogRow> rows = new();
    string message = "";

    public Func<string>? StatusProvider { get; set; }

    public NexusDialog(string title, string subtitle, Func<List<DialogRow>> rowsFn, string actionText,
                       Func<int, string>? onAction, bool closeAfterAction, bool allowCancel)
    {
        this.title = title; this.subtitle = subtitle; this.rowsFn = rowsFn; this.onAction = onAction;
        closeAfter = closeAfterAction; this.allowCancel = allowCancel;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(640, 548);
        BackColor = Color.FromArgb(7, 14, 25);
        DoubleBuffered = true;

        list.Bounds = new Rectangle(28, 104, 584, 330);
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = 62;
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Color.FromArgb(10, 20, 34);
        list.DrawItem += DrawRow;
        list.DoubleClick += (_, _) => RunAction();

        bAction.Text = actionText; bAction.Primary = true;
        bAction.Bounds = new Rectangle(28, 490, allowCancel ? 300 : 584, 42);
        bAction.Click += (_, _) => RunAction();
        bClose.Text = "CERRAR"; bClose.Bounds = new Rectangle(344, 490, 268, 42);
        bClose.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        bClose.Visible = allowCancel;

        Controls.AddRange(new Control[] { list, bAction, bClose });
        Load += (_, _) => Rebuild();
    }

    void Rebuild()
    {
        rows = rowsFn();
        int sel = list.SelectedIndex;
        list.Items.Clear();
        foreach (var _ in rows) list.Items.Add("·");
        if (rows.Count > 0) list.SelectedIndex = Math.Clamp(sel, 0, rows.Count - 1);
        list.Invalidate();
        Invalidate();
    }

    void RunAction()
    {
        int i = list.SelectedIndex;
        if (i < 0) { message = "Selecciona una opción."; Invalidate(); return; }
        string msg = onAction?.Invoke(i) ?? "";
        if (closeAfter) { DialogResult = DialogResult.OK; Close(); return; }
        message = msg;
        Rebuild();
    }

    void DrawRow(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= rows.Count) return;
        var row = rows[e.Index];
        var g = e.Graphics; Gfx.Smooth(g);
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using (var bg = new SolidBrush(sel ? Color.FromArgb(18, 48, 70) : Color.FromArgb(10, 20, 34))) g.FillRectangle(bg, e.Bounds);
        using (var bar = new SolidBrush(row.Enabled ? row.Color : Color.FromArgb(60, 70, 84))) g.FillRectangle(bar, e.Bounds.X, e.Bounds.Y + 6, 4, e.Bounds.Height - 12);
        using (var pen = new Pen(Color.FromArgb(24, 44, 64), 1f)) g.DrawLine(pen, e.Bounds.X, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        Gfx.Text(g, row.Title, Theme.Body(11, FontStyle.Bold), row.Enabled ? Theme.Text : Theme.Muted, e.Bounds.X + 16, e.Bounds.Y + 9);
        using var sb = new SolidBrush(Theme.Muted);
        g.DrawString(row.Sub, Theme.Body(9), sb, new RectangleF(e.Bounds.X + 16, e.Bounds.Y + 32, e.Bounds.Width - 130, 26));
        if (row.Right.Length > 0) Gfx.TextRight(g, row.Right, Theme.Body(11, FontStyle.Bold), row.Enabled ? Theme.Amber : Theme.Muted, e.Bounds.Right - 14, e.Bounds.Y + 20);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        using (var pen = new Pen(Theme.Cyan, 2f)) g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        Gfx.Text(g, title, Theme.Display(18), Theme.Cyan, 28, 22);
        Gfx.Text(g, subtitle, Theme.Body(10), Theme.Muted, 28, 62);
        using (var lp = new Pen(Theme.Line, 1f)) g.DrawLine(lp, 28, 92, Width - 28, 92);
        Gfx.Text(g, message, Theme.Body(10, FontStyle.Bold), Theme.Amber, 28, 442);
        if (StatusProvider != null) Gfx.Text(g, StatusProvider(), Theme.Body(9, FontStyle.Bold), Theme.Muted, 28, 464);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && allowCancel) { DialogResult = DialogResult.Cancel; Close(); return true; }
        if (keyData == Keys.Enter) { RunAction(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

/// <summary>Mensaje (información o confirmación) con estilo NEXUS.</summary>
internal sealed class MessageDialog : Form
{
    readonly string title, text;
    readonly Color accent;
    readonly float textH;

    public MessageDialog(string title, string text, Color accent, string yes, string? no)
    {
        this.title = title; this.text = text; this.accent = accent;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(7, 14, 25);
        DoubleBuffered = true;
        using (var g = CreateGraphics()) textH = g.MeasureString(text, Theme.Body(11), 580).Height;
        ClientSize = new Size(640, (int)(130 + textH + 80));

        var bYes = new NexusButton { Text = yes, Primary = true, Accent = accent, DialogResult = no == null ? DialogResult.OK : DialogResult.Yes };
        bYes.Bounds = new Rectangle(30, ClientSize.Height - 64, no == null ? 580 : 280, 44);
        Controls.Add(bYes);
        AcceptButton = bYes;
        if (no != null)
        {
            var bNo = new NexusButton { Text = no, DialogResult = DialogResult.No };
            bNo.Bounds = new Rectangle(330, ClientSize.Height - 64, 280, 44);
            Controls.Add(bNo);
            CancelButton = bNo;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        using (var pen = new Pen(accent, 2f)) g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        Gfx.Text(g, title, Theme.Display(17), accent, 30, 24);
        using (var lp = new Pen(Theme.Line, 1f)) g.DrawLine(lp, 30, 66, Width - 30, 66);
        using var tb = new SolidBrush(Theme.Text);
        g.DrawString(text, Theme.Body(11), tb, new RectangleF(30, 84, 580, textH + 10));
    }
}

internal static class Dlg
{
    public static void Info(IWin32Window owner, string title, string text, Color accent, string button = "ENTENDIDO")
    {
        using var d = new MessageDialog(title, text, accent, button, null);
        d.ShowDialog(owner);
    }

    public static bool Confirm(IWin32Window owner, string title, string text, string yes = "SÍ", string no = "NO")
    {
        using var d = new MessageDialog(title, text, Theme.Amber, yes, no);
        return d.ShowDialog(owner) == DialogResult.Yes;
    }
}

// ══════════════════════════════════════════════════════════════════════
// Screens
// ══════════════════════════════════════════════════════════════════════
// ═════════════════════════════ Intro cinemática ═════════════════════════════
internal sealed class IntroScreen : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly StarField stars = new(240);
    long last;
    float t, logoStart, typingEnd;
    bool done, logoStarted;
    int lastBlip = -1;
    readonly float[] lineStart;

    public event Action? Finished;

    static readonly (string Text, Color Color)[] Lines =
    {
        ("> ENLACE ESTABLECIDO ........ AÑO 2297", Color.FromArgb(48, 210, 238)),
        ("> NEXUS SYSTEMS // PROTOCOLO H3", Color.FromArgb(48, 210, 238)),
        ("> SEÑAL ANÓMALA DETECTADA EN LA CAPA 7", Color.FromArgb(255, 193, 64)),
        ("> IRIS: «Cadete, la realidad tiene un borde. Y alguien lo cruzó.»", Color.FromArgb(190, 160, 255)),
        ("> INICIANDO INMERSIÓN ...", Color.FromArgb(90, 235, 160)),
    };

    public IntroScreen()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Black;
        lineStart = new float[Lines.Length];
        float cursor = 0.7f;
        for (int i = 0; i < Lines.Length; i++) { lineStart[i] = cursor; cursor += Lines[i].Text.Length / 48f + 0.45f; }
        typingEnd = cursor;
        logoStart = typingEnd + 0.3f;
        timer.Tick += (_, _) => Step();
        timer.Start();
        last = clock.ElapsedTicks;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    public void Advance()
    {
        if (done) return;
        if (t < logoStart) { t = logoStart + 0.01f; return; }
        if (t < logoStart + 3.2f) { t = logoStart + 3.2f; return; }
        done = true; timer.Stop();
        Finished?.Invoke();
    }

    protected override void OnMouseDown(MouseEventArgs e) { Advance(); base.OnMouseDown(e); }

    void Step()
    {
        long now = clock.ElapsedTicks;
        float dt = Math.Min(0.1f, (now - last) / (float)Stopwatch.Frequency);
        last = now;
        t += dt;
        float since = t - logoStart;
        stars.Speed = since < 0 ? 0.10f : 0.08f + 1.6f * MathF.Exp(-since * 2.5f);
        if (!logoStarted && since >= 0) { logoStarted = true; Sfx.Play("boot"); Sfx.StartMusic(); }
        if (since < 0)
            for (int i = lastBlip + 1; i < Lines.Length; i++)
                if (t >= lineStart[i]) { Sfx.Play("blip"); lastBlip = i; }
        stars.Update(dt);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        var r = ClientRectangle;
        if (r.Width < 100 || r.Height < 100) return;
        using (var b = new SolidBrush(Color.FromArgb(3, 6, 12))) g.FillRectangle(b, r);
        float since = t - logoStart;
        stars.Draw(g, r, Color.FromArgb(170, 220, 245), since >= 0 && since < 1.6f);

        // Texto tipo terminal
        float fade = since < 0 ? 1f : Math.Max(0f, 1f - since * 2f);
        if (fade > 0f)
        {
            float x = Width * 0.12f, y = Height * 0.30f;
            var font = Theme.Mono(15, FontStyle.Bold);
            for (int i = 0; i < Lines.Length; i++)
            {
                if (t < lineStart[i]) break;
                int chars = Math.Clamp((int)((t - lineStart[i]) * 48f), 0, Lines[i].Text.Length);
                Gfx.Text(g, Lines[i].Text.Substring(0, chars), font, Color.FromArgb((int)(255 * fade), Lines[i].Color), x, y + i * 38);
                if (chars < Lines[i].Text.Length || (i == Lines.Length - 1 && t < typingEnd + 0.3f))
                {
                    if (((int)(t * 4)) % 2 == 0)
                    {
                        var w = g.MeasureString(Lines[i].Text.Substring(0, chars), font).Width;
                        using var cb = new SolidBrush(Color.FromArgb((int)(220 * fade), Theme.Cyan));
                        g.FillRectangle(cb, x + w - 6, y + i * 38 + 3, 10, 20);
                    }
                }
            }
            Gfx.Text(g, "[ cualquier tecla o clic para omitir ]", Theme.Body(9), Theme.A(Theme.Muted, (int)(160 * fade)), Width - 280, Height - 36);
        }

        // Logo
        if (since >= 0)
        {
            float px = Math.Min(Width / 6.2f, Height / 3.2f);
            float top = Height * 0.26f;
            if (since < 1.4f)
            {
                float rad = since * Width * 0.7f;
                using var ring = new Pen(Color.FromArgb((int)(180 * (1f - since / 1.4f)), Theme.Cyan), 3f);
                g.DrawEllipse(ring, Width / 2f - rad, Height * 0.44f - rad * 0.55f, rad * 2f, rad * 1.1f);
            }
            float bottom = Gfx.DrawLogo(g, Width / 2f, top, px, t, since);
            Gfx.TextC(g, "NEXUS SYSTEMS  /  PROTOCOLO H3", Theme.Body(11, FontStyle.Bold), Color.FromArgb((int)(255 * Math.Clamp((since - 1.1f) / 0.6f, 0f, 1f)), Theme.Cyan), new RectangleF(0, top - 34, Width, 24));
            float sa = Math.Clamp((since - 1.5f) / 0.8f, 0f, 1f);
            Gfx.TextC(g, "LA REALIDAD ES SOLO EL PRIMER LÍMITE", Theme.Display(16), Color.FromArgb((int)(255 * sa), 195, 211, 226), new RectangleF(0, bottom + 8, Width, 34));
            if (since > 3f && ((int)(t * 2)) % 2 == 0)
                Gfx.TextC(g, "PRESIONA CUALQUIER TECLA", Theme.Body(11, FontStyle.Bold), Theme.Muted, new RectangleF(0, Height * 0.80f, Width, 28));
            if (since < 0.5f)
            {
                using var fl = new SolidBrush(Color.FromArgb((int)(200 * (1f - since / 0.5f)), 255, 255, 255));
                g.FillRectangle(fl, r);
            }
        }
        using (var sc = new Pen(Color.FromArgb(14, 0, 0, 0), 1f)) for (int y2 = 0; y2 < Height; y2 += 3) g.DrawLine(sc, 0, y2, Width, y2);
        if (t < 0.8f)
        {
            using var fi = new SolidBrush(Color.FromArgb((int)(255 * (1f - t / 0.8f)), 0, 0, 0));
            g.FillRectangle(fi, r);
        }
    }
}

// ═════════════════════════════ Menú principal ═════════════════════════════
internal sealed class MenuScreen : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly StarField stars = new(170);
    readonly NexusButton[] buttons;
    readonly NexusButton bSound;
    long last;
    float t;

    public MenuScreen(Action onStart, Action onHelp, Action onQuit)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        var start = new NexusButton { Text = "INICIAR NUEVA INMERSIÓN   ›", Primary = true, Height = 56, Font = Theme.Body(11, FontStyle.Bold) };
        start.Click += (_, _) => onStart();
        var help = new NexusButton { Text = "CÓMO JUGAR" };
        help.Click += (_, _) => onHelp();
        bSound = new NexusButton();
        UpdateSoundText();
        bSound.Click += (_, _) => { Sfx.Toggle(); UpdateSoundText(); };
        var quit = new NexusButton { Text = "CERRAR SISTEMA" };
        quit.Click += (_, _) => onQuit();
        buttons = new[] { start, help, bSound, quit };
        foreach (var b in buttons) { b.Visible = false; Controls.Add(b); }
        timer.Tick += (_, _) => Step();
        timer.Start();
        last = clock.ElapsedTicks;
    }

    void UpdateSoundText() => bSound.Text = Sfx.Muted ? "SONIDO: DESACTIVADO" : "SONIDO: ACTIVADO";

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int bw = Math.Min(460, Math.Max(200, Width - 80));
        int x = (Width - bw) / 2, y = (int)(Height * 0.50f);
        foreach (var b in buttons) { b.SetBounds(x, y, bw, b.Height); y += b.Height + 14; }
    }

    void Step()
    {
        long now = clock.ElapsedTicks;
        float dt = Math.Min(0.1f, (now - last) / (float)Stopwatch.Frequency);
        last = now; t += dt;
        for (int i = 0; i < buttons.Length; i++) if (!buttons[i].Visible && t > 0.6f + 0.12f * i) buttons[i].Visible = true;
        stars.Update(dt);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        if (Width < 100 || Height < 100) return;
        Backdrop.Draw(g, ClientRectangle, stars, t, Theme.Cyan);
        float px = Math.Min(Width / 6.5f, Height / 4.4f);
        float top = Height * 0.10f;
        Gfx.TextC(g, "NEXUS SYSTEMS  /  PROTOCOLO H3", Theme.Body(11, FontStyle.Bold), Theme.Cyan, new RectangleF(0, top - 30, Width, 24));
        float bottom = Gfx.DrawLogo(g, Width / 2f, top, px, t, 99f);
        Gfx.TextC(g, "LA REALIDAD ES SOLO EL PRIMER LÍMITE", Theme.Display(15), Color.FromArgb(195, 211, 226), new RectangleF(0, bottom + 4, Width, 32));
        Gfx.TextC(g, "H3 / v2.0   •   SESIÓN LOCAL   •   IRIS EN LÍNEA", Theme.Body(9, FontStyle.Bold), Color.FromArgb(112, 143, 167), new RectangleF(0, Height - 40, Width, 24));
        if (t < 0.8f)
        {
            using var fi = new SolidBrush(Color.FromArgb((int)(255 * (1f - t / 0.8f)), 0, 0, 0));
            g.FillRectangle(fi, ClientRectangle);
        }
    }
}

// ═════════════════════════════ Tarjeta de arquetipo ═════════════════════════════
internal sealed class ClassCard : Control
{
    public Archetype Role { get; }
    public bool Selected { get; set; }
    readonly string title, passive, skill;
    readonly Color color;
    bool hover;

    public ClassCard(Archetype role)
    {
        Role = role;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        switch (role)
        {
            case Archetype.Vanguardia:
                title = "VANGUARDIA"; color = Theme.Red;
                passive = "+4 de ataque, 10 de escudo inicial y 18% de probabilidad de crítico.";
                skill = "Golpe de ruptura: daño doble que ignora armadura y guardia."; break;
            case Archetype.Tecnico:
                title = "TÉCNICO"; color = Theme.Green;
                passive = "Analizar entidades no gasta turno. Empieza con 1 pista IRIS.";
                skill = "Sobrecarga: daño eléctrico que aturde al enemigo."; break;
            default:
                title = "EXPLORADOR"; color = Theme.Cyan;
                passive = "Se mueve con 2 de energía, ve 2 zonas a la redonda y empieza con un chip de escaneo.";
                skill = "Evasión táctica: esquiva el siguiente ataque."; break;
        }
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        g.Clear(Color.FromArgb(10, 20, 34));
        var r = new RectangleF(2, 2, Width - 5, Height - 5);
        using var path = Theme.Round(r, 10);
        using (var br = new LinearGradientBrush(r, Selected ? Color.FromArgb(22, 50, 74) : Theme.Panel2, Color.FromArgb(12, 24, 40), 90f)) g.FillPath(br, path);
        if (Selected) Gfx.Glow(g, path, color, 2);
        using (var pen = new Pen(Selected ? color : hover ? Theme.A(color, 150) : Theme.Line, Selected ? 2.5f : 1.3f)) g.DrawPath(pen, path);
        var ic = new RectangleF(18, 18, 44, 44);
        using (var ib = new SolidBrush(Theme.A(color, 60))) g.FillEllipse(ib, ic);
        using (var ip = new Pen(color, 2f)) g.DrawEllipse(ip, ic);
        Gfx.TextC(g, title.Substring(0, 1), Theme.Display(16), color, ic);
        Gfx.Text(g, title, Theme.Display(15), Theme.Text, 74, 26);
        if (Selected) Gfx.Text(g, "SELECCIONADO", Theme.Body(7.5f, FontStyle.Bold), color, 76, 50);
        Gfx.Text(g, "PASIVA", Theme.Body(8, FontStyle.Bold), color, 18, 82);
        using var tb = new SolidBrush(Theme.Text);
        g.DrawString(passive, Theme.Body(9), tb, new RectangleF(18, 100, Width - 36, 62));
        Gfx.Text(g, "HABILIDAD", Theme.Body(8, FontStyle.Bold), color, 18, 160);
        g.DrawString(skill, Theme.Body(9), tb, new RectangleF(18, 178, Width - 36, 62));
    }
}

// ═════════════════════════════ Registro del cadete ═════════════════════════════
internal sealed class RegistrationScreen : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly StarField stars = new(140);
    readonly Panel box;
    readonly ClassCard[] cards = new ClassCard[3];
    long last;
    float t;

    public event Action<string, int, int, int, Archetype>? Start;
    public event Action? Back;

    static readonly Color BoxColor = Color.FromArgb(10, 20, 34);

    public RegistrationScreen()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        box = new Panel { Size = new Size(900, 620), BackColor = BoxColor };
        box.Paint += (_, e) => { using var pen = new Pen(Theme.Cyan, 1.5f); e.Graphics.DrawRectangle(pen, 0, 0, box.Width - 1, box.Height - 1); };

        Label L(string text, Font f, Color c, int x, int y) => new() { Text = text, Font = f, ForeColor = c, BackColor = BoxColor, AutoSize = true, Location = new Point(x, y) };
        NumericUpDown Num(int value, int min, int max, int x) => new()
        {
            Minimum = min, Maximum = max, Value = value, Location = new Point(x, 128), Width = 110,
            Font = Theme.Body(12), BackColor = Theme.Panel2, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
        };

        var name = new TextBox
        {
            Location = new Point(32, 128), Width = 330, MaxLength = 18, Text = "Cadete", Font = Theme.Body(12),
            BackColor = Theme.Panel2, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
        };
        var age = Num(20, 18, 99, 390);
        var energy = Num(80, 30, 100, 520);
        var stability = Num(90, 40, 100, 650);

        box.Controls.Add(L("IDENTIFICACIÓN DEL CADETE", Theme.Display(20), Theme.Cyan, 32, 22));
        box.Controls.Add(L("Completa los parámetros biométricos y elige tu arquetipo para autorizar la inmersión.", Theme.Body(10), Theme.Muted, 34, 64));
        var small = Theme.Body(8.5f, FontStyle.Bold);
        box.Controls.Add(L("NOMBRE / IDENTIFICADOR", small, Theme.Muted, 32, 104));
        box.Controls.Add(L("EDAD (MÍN. 18)", small, Theme.Muted, 390, 104));
        box.Controls.Add(L("ENERGÍA (30–100)", small, Theme.Muted, 520, 104));
        box.Controls.Add(L("ESTABILIDAD (40–100)", small, Theme.Muted, 650, 104));
        box.Controls.AddRange(new Control[] { name, age, energy, stability });
        box.Controls.Add(L("ELIGE TU ARQUETIPO", Theme.Body(10, FontStyle.Bold), Theme.Cyan, 32, 186));

        var roles = new[] { Archetype.Vanguardia, Archetype.Tecnico, Archetype.Explorador };
        for (int i = 0; i < 3; i++)
        {
            var card = new ClassCard(roles[i]) { Bounds = new Rectangle(32 + i * 284, 214, 268, 250), Selected = i == 0 };
            cards[i] = card;
            card.Click += (_, _) => { foreach (var c in cards) { c.Selected = ReferenceEquals(c, card); c.Invalidate(); } Sfx.Play("click"); };
            box.Controls.Add(card);
        }
        box.Controls.Add(L("Reglas base del protocolo H3: edad mínima 18, energía mínima 30 y estabilidad mínima 40.", Theme.Body(9), Theme.Muted, 34, 486));

        var launch = new NexusButton { Text = "AUTORIZAR E INICIAR   ›", Primary = true, Bounds = new Rectangle(32, 540, 400, 52) };
        launch.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { Dlg.Info(this, "NEXUS // SISTEMA", "Ingresa un nombre para el cadete.", Theme.Amber); return; }
            var role = cards.First(c => c.Selected).Role;
            Start?.Invoke(name.Text.Trim(), (int)age.Value, (int)energy.Value, (int)stability.Value, role);
        };
        var back = new NexusButton { Text = "VOLVER", Bounds = new Rectangle(450, 540, 200, 52) };
        back.Click += (_, _) => Back?.Invoke();
        box.Controls.Add(launch); box.Controls.Add(back);
        Controls.Add(box);

        timer.Tick += (_, _) => Step();
        timer.Start();
        last = clock.ElapsedTicks;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        box.Location = new Point(Math.Max(0, (Width - box.Width) / 2), Math.Max(0, (Height - box.Height) / 2));
    }

    void Step()
    {
        long now = clock.ElapsedTicks;
        float dt = Math.Min(0.1f, (now - last) / (float)Stopwatch.Frequency);
        last = now; t += dt;
        stars.Update(dt);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Gfx.Smooth(e.Graphics);
        Backdrop.Draw(e.Graphics, ClientRectangle, stars, t, Theme.Cyan);
    }
}

// ═════════════════════════════ Resultados ═════════════════════════════
internal sealed class ResultScreen : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly StarField stars = new(140);
    readonly NexusButton bAgain, bMenu;
    readonly bool victory;
    readonly string rank;
    readonly (string Label, string Value)[] stats;
    long last;
    float t;

    public ResultScreen(GameSession s, bool victory, Action onAgain, Action onMenu)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        this.victory = victory;
        rank = s.Rank;
        stats = new (string, string)[]
        {
            ("CADETE", s.Name), ("ARQUETIPO", s.RoleName), ("NIVEL ALCANZADO", s.Level.ToString()),
            ("ENTIDADES DERROTADAS", s.Kills.ToString()), ("PISTAS IRIS", $"{s.Clues}/3"), ("FRAGMENTOS", s.Fragments.ToString()),
            ("ZONAS EXPLORADAS", s.Explored.ToString()), ("MOVIMIENTOS", s.Moves.ToString()), ("PUNTUACIÓN", s.Score.ToString()),
        };
        bAgain = new NexusButton { Text = "NUEVA INMERSIÓN", Primary = true, Height = 50 };
        bAgain.Click += (_, _) => onAgain();
        bMenu = new NexusButton { Text = "MENÚ PRINCIPAL", Height = 50 };
        bMenu.Click += (_, _) => onMenu();
        Controls.Add(bAgain); Controls.Add(bMenu);
        timer.Tick += (_, _) => Step();
        timer.Start();
        last = clock.ElapsedTicks;
        Sfx.Play(victory ? "win" : "lose");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        int y = (int)(Height * 0.30f) + 350;
        int w = 300, gap = 20, x = (Width - (w * 2 + gap)) / 2;
        bAgain.SetBounds(x, y, w, 50);
        bMenu.SetBounds(x + w + gap, y, w, 50);
    }

    void Step()
    {
        long now = clock.ElapsedTicks;
        float dt = Math.Min(0.1f, (now - last) / (float)Stopwatch.Frequency);
        last = now; t += dt;
        stars.Update(dt);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        if (Width < 200 || Height < 300) return;
        Color tint = victory ? Theme.Cyan : Theme.Red;
        Backdrop.Draw(g, ClientRectangle, stars, t, tint);
        Gfx.TextC(g, victory ? "MISIÓN COMPLETADA" : "INMERSIÓN FINALIZADA", Theme.DisplayPx(Math.Min(60f, Width / 14f)), tint, new RectangleF(0, Height * 0.07f, Width, Height * 0.1f));
        Gfx.TextC(g, victory ? "Has regresado al punto de extracción con el núcleo de la anomalía." : "La señal del cadete se perdió en la anomalía.",
            Theme.Body(12), Theme.Muted, new RectangleF(0, Height * 0.07f + Height * 0.1f, Width, 30));

        float pw = Math.Min(900f, Width - 60f), px = (Width - pw) / 2f, py = Height * 0.30f;
        Gfx.Frame(g, new RectangleF(px, py, pw, 330), "INFORME DE LA INMERSIÓN", tint);
        for (int i = 0; i < stats.Length; i++)
        {
            float y = py + 44 + i * 30;
            Gfx.Text(g, stats[i].Label, Theme.Body(9, FontStyle.Bold), Theme.Muted, px + 24, y + 3);
            Gfx.Text(g, stats[i].Value, Theme.Display(13), Theme.Text, px + 230, y);
        }
        float k = Math.Clamp(t / 0.6f, 0f, 1f);
        Color rc = rank switch { "S" => Theme.Amber, "A" => Theme.Green, "B" => Theme.Cyan, "C" => Theme.Muted, _ => Theme.Red };
        float cx = px + pw - 150, cy = py + 165;
        for (int i = 6; i >= 1; i--)
        {
            float rad = 110f * k * i / 6f;
            using var b = new SolidBrush(Theme.A(rc, 14));
            g.FillEllipse(b, cx - rad, cy - rad, rad * 2, rad * 2);
        }
        Gfx.TextC(g, rank, Theme.DisplayPx(150f * (0.6f + 0.4f * k)), Color.FromArgb((int)(255 * k), rc), new RectangleF(cx - 120, cy - 110, 240, 220));
        Gfx.TextC(g, "RANGO", Theme.Body(10, FontStyle.Bold), Theme.Muted, new RectangleF(cx - 100, cy + 92, 200, 22));
    }
}

// ══════════════════════════════════════════════════════════════════════
// GameScreen
// ══════════════════════════════════════════════════════════════════════
internal sealed class HeaderBar : Control
{
    public string Info { get; set; } = "";

    public HeaderBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 58;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; Gfx.Smooth(g);
        g.Clear(Color.FromArgb(7, 14, 25));
        Gfx.Text(g, "NEXUS", Theme.Display(22), Theme.Cyan, 18, 10);
        Gfx.Text(g, "H3 / v2.0   •   EXPLORACIÓN DE REALIDAD", Theme.Body(9, FontStyle.Bold), Theme.Muted, 126, 24);
        Gfx.TextRight(g, Info, Theme.Body(10, FontStyle.Bold), Theme.Text, Width - 420, 20);
        using var pen = new Pen(Theme.A(Theme.Cyan, 110), 1f);
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

/// <summary>Pantalla principal de la partida: une la lógica (GameSession) con todas las vistas.</summary>
internal sealed class GameScreen : Panel
{
    readonly GameSession S;
    readonly HeaderBar header = new();
    readonly HudView hud = new();
    readonly InventoryView inv = new();
    readonly MissionView mission = new();
    readonly WorldView world = new();
    readonly CombatView combat = new();
    readonly RichTextBox log = new();
    readonly FlowLayoutPanel actions = new();
    readonly NexusButton bAnalyze, bRest, bShop, bAttack, bDefend, bSkill, bFlee, bSound;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    long last;
    float endTimer = -1f;
    bool ended;

    public event Action<bool>? Ended;
    public event Action? ExitRequested;

    public GameScreen(GameSession session)
    {
        S = session;
        Dock = DockStyle.Fill;
        BackColor = Theme.Bg;
        DoubleBuffered = true;
        hud.S = S; inv.S = S; mission.S = S; world.S = S; combat.S = S;

        // ── Disposición general ──
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Theme.Bg, Padding = new Padding(12, 8, 12, 12) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 292));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var left = TwoRows(392);
        hud.Dock = DockStyle.Fill; hud.Margin = new Padding(0, 0, 0, 8);
        inv.Dock = DockStyle.Fill; inv.Margin = Padding.Empty;
        left.Controls.Add(hud, 0, 0); left.Controls.Add(inv, 0, 1);

        var right = TwoRows(330);
        mission.Dock = DockStyle.Fill; mission.Margin = new Padding(0, 0, 0, 8);
        var logFrame = new FramePanel { Title = "REGISTRO DE EVENTOS", Accent = Theme.Green, Dock = DockStyle.Fill, Margin = Padding.Empty };
        log.Dock = DockStyle.Fill; log.ReadOnly = true; log.BorderStyle = BorderStyle.None;
        log.BackColor = Color.FromArgb(11, 22, 37); log.ForeColor = Theme.Text; log.Font = Theme.Body(9.5f);
        log.ScrollBars = RichTextBoxScrollBars.Vertical; log.TabStop = false; log.DetectUrls = false; log.Cursor = Cursors.Default;
        logFrame.Controls.Add(log);
        right.Controls.Add(mission, 0, 0); right.Controls.Add(logFrame, 0, 1);

        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Bg, Margin = new Padding(8, 0, 8, 0) };
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        center.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        var stage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Margin = Padding.Empty };
        world.Dock = DockStyle.Fill; combat.Dock = DockStyle.Fill; combat.Visible = false;
        stage.Controls.Add(world); stage.Controls.Add(combat);
        actions.Dock = DockStyle.Fill; actions.FlowDirection = FlowDirection.LeftToRight; actions.WrapContents = false;
        actions.BackColor = Theme.Bg; actions.Padding = Padding.Empty; actions.Margin = Padding.Empty;
        center.Controls.Add(stage, 0, 0); center.Controls.Add(actions, 0, 1);

        root.Controls.Add(left, 0, 0); root.Controls.Add(center, 1, 0); root.Controls.Add(right, 2, 0);
        Controls.Add(root);

        // ── Botones de acción ──
        bAnalyze = MakeAction("ANALIZAR ZONA", "Q", () => Act(() => { if (S.InCombat) S.AnalyzeEntity(); else S.AnalyzeZone(); }));
        bRest = MakeAction("DESCANSAR", "R", () => Act(S.Rest));
        bShop = MakeAction("MERCADER", "M", () => Act(S.OpenShop));
        bAttack = MakeAction("ATACAR", "A", () => Act(S.DoAttack), true);
        bDefend = MakeAction("DEFENDER", "D", () => Act(S.DoDefend));
        bSkill = MakeAction("HABILIDAD", "F", () => Act(S.DoSkill));
        bFlee = MakeAction("HUIR", "X", () => Act(S.DoFlee));
        actions.Resize += (_, _) => LayoutButtons();

        // ── Cabecera ──
        bSound = new NexusButton { Height = 34, Width = 170 };
        UpdateSoundText();
        bSound.Click += (_, _) => { Sfx.Toggle(); UpdateSoundText(); };
        var bMenu = new NexusButton { Text = "MENÚ  [ESC]", Height = 34, Width = 130 };
        bMenu.Click += (_, _) => AskExit();
        header.Controls.Add(bSound); header.Controls.Add(bMenu);
        header.Dock = DockStyle.Top;
        header.Resize += (_, _) =>
        {
            bMenu.Location = new Point(header.Width - bMenu.Width - 16, 12);
            bSound.Location = new Point(bMenu.Left - bSound.Width - 10, 12);
        };
        Controls.Add(header);

        // ── Eventos del juego ──
        S.Logged += AddLog;
        S.Fx += combat.OnFx;
        S.Cue += Sfx.Play;
        inv.SlotClicked += i => Act(() => S.UseItem(i));
        world.CellClicked += OnCellClicked;

        timer.Tick += (_, _) => Step();
        S.Begin();
        RefreshState();
        last = clock.ElapsedTicks;
        timer.Start();
    }

    static TableLayoutPanel TwoRows(int topHeight)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Bg, Margin = Padding.Empty };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, topHeight));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        return t;
    }

    NexusButton MakeAction(string text, string key, Action click, bool primary = false)
    {
        var b = new NexusButton { Text = text, Hotkey = key, Primary = primary, Height = 50, Margin = new Padding(0, 8, 8, 0) };
        b.Click += (_, _) => click();
        actions.Controls.Add(b);
        return b;
    }

    void UpdateSoundText() => bSound.Text = Sfx.Muted ? "SONIDO: NO" : "SONIDO: SÍ";

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }

    // ── Bucle de animación ──
    void Step()
    {
        long now = clock.ElapsedTicks;
        float dt = Math.Min(0.1f, (now - last) / (float)Stopwatch.Frequency);
        last = now;
        hud.Tick(dt);
        if (combat.Visible) combat.Tick(dt); else world.Tick(dt);
        if (endTimer >= 0f)
        {
            endTimer -= dt;
            if (endTimer < 0f)
            {
                endTimer = -1f;
                timer.Stop();
                bool win = S.Phase == GamePhase.Won;
                BeginInvoke(new Action(() => Ended?.Invoke(win)));
            }
        }
    }

    // ── Acciones ──
    void Act(Action a)
    {
        if (ended) return;
        a();
        After();
    }

    void After()
    {
        ProcessPending();
        RefreshState();
        if (!ended && (S.Phase == GamePhase.Won || S.Phase == GamePhase.Lost))
        {
            ended = true;
            endTimer = 1.8f;
        }
    }

    void StepMove(int dr, int dc) => Act(() => S.TryMove(dr, dc));

    void OnCellClicked(int r, int c)
    {
        if (ended) return;
        int dr = r - S.Row, dc = c - S.Col;
        if (dr == 0 && dc == 0) return;
        if (Math.Abs(dr) + Math.Abs(dc) == 1) StepMove(dr, dc);
        else AddLog("Selecciona una zona adyacente.", LogKind.Warn);
    }

    void AskExit()
    {
        if (ended) return;
        if (Dlg.Confirm(this, "PAUSA", "¿Abandonar la inmersión y volver al menú principal? Se perderá el progreso de esta partida.", "ABANDONAR", "CONTINUAR"))
            BeginInvoke(new Action(() => ExitRequested?.Invoke()));
    }

    public bool HandleKey(Keys keyData)
    {
        if ((keyData & Keys.Modifiers) != 0 || ended) return false;
        bool fight = S.Foe != null;
        switch (keyData)
        {
            case Keys.Up: case Keys.W: if (!fight) StepMove(-1, 0); return true;
            case Keys.Down: case Keys.S: if (!fight) StepMove(1, 0); return true;
            case Keys.Left: if (!fight) StepMove(0, -1); return true;
            case Keys.Right: if (!fight) StepMove(0, 1); return true;
            case Keys.A: if (fight) Act(S.DoAttack); else StepMove(0, -1); return true;
            case Keys.D: if (fight) Act(S.DoDefend); else StepMove(0, 1); return true;
            case Keys.Q: Act(() => { if (S.InCombat) S.AnalyzeEntity(); else S.AnalyzeZone(); }); return true;
            case Keys.R: Act(S.Rest); return true;
            case Keys.F: Act(S.DoSkill); return true;
            case Keys.X: Act(S.DoFlee); return true;
            case Keys.M: Act(S.OpenShop); return true;
            case Keys.Escape: AskExit(); return true;
        }
        if (keyData >= Keys.D1 && keyData <= Keys.D8) { int i = keyData - Keys.D1; Act(() => S.UseItem(i)); return true; }
        if (keyData >= Keys.NumPad1 && keyData <= Keys.NumPad8) { int i = keyData - Keys.NumPad1; Act(() => S.UseItem(i)); return true; }
        return false;
    }

    // ── Diálogos pendientes (tienda, registros, subida de nivel) ──
    void ProcessPending()
    {
        while (S.Pending.Count > 0)
        {
            var p = S.Pending.Dequeue();
            switch (p.Kind)
            {
                case PendingKind.Lore: Dlg.Info(this, p.Title, p.Text, Theme.Cyan); break;
                case PendingKind.Shop: ShowShop(); break;
                default: ShowLevelUp(p.Title); break;
            }
        }
    }

    void ShowShop()
    {
        using var dlg = new NexusDialog("MERCADER IRIS", "Intercambia fragmentos por suministros.",
            () => S.ShopStock.Select(it => new DialogRow
            {
                Title = it.Name, Sub = it.Description, Color = it.Color, Right = $"{it.Price} FR",
                Enabled = S.Fragments >= it.Price && S.Items.Count < GameSession.MaxItems,
            }).ToList(),
            "COMPRAR", i => S.Buy(i), false, true);
        dlg.StatusProvider = () => $"FRAGMENTOS: {S.Fragments}   ·   INVENTARIO {S.Items.Count}/{GameSession.MaxItems}";
        dlg.ShowDialog(this);
    }

    void ShowLevelUp(string title)
    {
        using var dlg = new NexusDialog(title + " ALCANZADO", "Elige una mejora permanente para tu cadete.",
            () => GameSession.Perks.Select(p => new DialogRow { Title = p.Name, Sub = p.Desc, Color = Theme.Amber }).ToList(),
            "ELEGIR MEJORA", i => { S.ApplyPerk(i); return ""; }, true, false);
        dlg.ShowDialog(this);
    }

    // ── Estado visual ──
    void RefreshState()
    {
        bool locked = S.Phase == GamePhase.Won || S.Phase == GamePhase.Lost;
        bool fight = S.Foe != null;
        combat.Visible = fight; world.Visible = !fight;
        bAttack.Visible = fight; bDefend.Visible = fight; bFlee.Visible = fight;
        bRest.Visible = !fight;
        bShop.Visible = !fight && S.At(S.Row, S.Col).Type == Zone.Mercader;
        bAnalyze.Text = fight ? "ANALIZAR ENTIDAD" : "ANALIZAR ZONA";
        if (fight)
        {
            bSkill.Text = S.SkillCd > 0 ? $"{S.SkillName.ToUpperInvariant()} · CD {S.SkillCd}" : $"{S.SkillName.ToUpperInvariant()} · -{S.SkillCost} EN";
            bSkill.Enabled = !locked && S.SkillCd == 0 && S.Energy > S.SkillCost;
        }
        else
        {
            bSkill.Text = S.ExploreSkillCost > 0 ? $"{S.ExploreSkillName.ToUpperInvariant()} · -{S.ExploreSkillCost} EN" : S.ExploreSkillName.ToUpperInvariant();
            bSkill.Enabled = !locked;
        }
        foreach (var b in new[] { bAnalyze, bRest, bShop, bAttack, bDefend, bFlee }) b.Enabled = !locked;
        header.Info = $"CADETE // {S.Name}   ·   ZONA ({S.Row},{S.Col})   ·   MOVS {S.Moves}";
        header.Invalidate(); mission.Invalidate(); inv.Invalidate();
        LayoutButtons();
    }

    void LayoutButtons()
    {
        var vis = actions.Controls.Cast<Control>().Where(c => c.Visible).ToList();
        if (vis.Count == 0) return;
        int w = Math.Clamp((actions.Width - 8 * vis.Count) / vis.Count, 90, 260);
        foreach (var c in vis) c.Width = w;
    }

    void AddLog(string text, LogKind kind)
    {
        if (log.IsDisposed) return;
        Color c = kind switch
        {
            LogKind.Good => Theme.Green,
            LogKind.Bad => Theme.Red,
            LogKind.Warn => Theme.Amber,
            LogKind.Story => Color.FromArgb(190, 160, 255),
            LogKind.System => Theme.Cyan,
            _ => Color.FromArgb(200, 218, 232),
        };
        log.SelectionStart = log.TextLength;
        log.SelectionLength = 0;
        log.SelectionColor = c;
        log.AppendText("› " + text + "\n");
        log.SelectionColor = log.ForeColor;
        log.ScrollToCaret();
    }
}

// ══════════════════════════════════════════════════════════════════════
// Sfx
// ══════════════════════════════════════════════════════════════════════
/// <summary>
/// Audio 100% original, generado por código (sin archivos ni música con derechos de autor).
/// Música: SoundPlayer en bucle. Efectos: winmm/MCI (varios a la vez). Todo está protegido con try/catch.
/// </summary>
internal static class Sfx
{
    const int Rate = 22050;
    static readonly object gate = new();
    static bool ready, wantMusic, playing;
    static SoundPlayer? music;
    static string? dir;
    static readonly Random noiseRng = new(5);

    public static bool Muted { get; private set; }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    static extern int mciSendString(string command, StringBuilder? ret, int retLen, IntPtr hwnd);

    public static void Init()
    {
        lock (gate)
        {
            if (ready) return;
            try
            {
                dir = Path.Combine(Path.GetTempPath(), "nexus_audio_" + Environment.ProcessId);
                Directory.CreateDirectory(dir);
                foreach (var kv in Bank())
                {
                    string path = Path.Combine(dir, kv.Key + ".wav");
                    File.WriteAllBytes(path, Wav(kv.Value));
                    mciSendString($"open \"{path}\" type waveaudio alias nx_{kv.Key}", null, 0, IntPtr.Zero);
                }
                music = new SoundPlayer(new MemoryStream(Wav(Music())));
                music.Load();
                ready = true;
            }
            catch { ready = false; }
            if (ready && wantMusic) PlayMusic();
        }
    }

    public static void StartMusic()
    {
        lock (gate)
        {
            wantMusic = true;
            if (ready) PlayMusic();
        }
    }

    static void PlayMusic()
    {
        if (Muted || playing || music == null) return;
        try { music.PlayLooping(); playing = true; } catch { }
    }

    public static void Play(string name)
    {
        if (!ready || Muted) return;
        try { mciSendString($"play nx_{name} from 0", null, 0, IntPtr.Zero); } catch { }
    }

    public static bool Toggle()
    {
        lock (gate)
        {
            Muted = !Muted;
            try
            {
                if (Muted) { music?.Stop(); playing = false; }
                else if (wantMusic) PlayMusic();
            }
            catch { }
            return Muted;
        }
    }

    public static void Shutdown()
    {
        try
        {
            music?.Stop();
            mciSendString("close all", null, 0, IntPtr.Zero);
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch { }
    }

    // ───────────── Síntesis ─────────────
    static byte[] Wav(short[] data)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int bytes = data.Length * 2;
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
        w.Write(Encoding.ASCII.GetBytes("WAVE")); w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
        foreach (var s in data) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }

    // wave: 0 seno, 1 cuadrada, 2 sierra
    static short[] Tone(double f0, double f1, double dur, double vol, int wave = 0, double decay = 4)
    {
        int n = (int)(Rate * dur);
        var d = new short[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / n;
            double f = f0 + (f1 - f0) * t;
            ph += 2 * Math.PI * f / Rate;
            double s = wave == 0 ? Math.Sin(ph)
                     : wave == 1 ? (Math.Sin(ph) >= 0 ? 0.6 : -0.6)
                     : 2 * (ph / (2 * Math.PI) - Math.Floor(ph / (2 * Math.PI))) - 1;
            double env = Math.Exp(-decay * t) * Math.Min(1.0, i / (Rate * 0.004));
            d[i] = (short)(s * env * vol * 32767);
        }
        return d;
    }

    static short[] Noise(double dur, double vol, double decay = 6, double lp = 0.3)
    {
        int n = (int)(Rate * dur);
        var d = new short[n];
        double y = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / n;
            double x = noiseRng.NextDouble() * 2 - 1;
            y += lp * (x - y);
            d[i] = (short)(y * Math.Exp(-decay * t) * vol * 32767);
        }
        return d;
    }

    static short[] Mix(params short[][] parts)
    {
        int n = parts.Max(p => p.Length);
        var d = new short[n];
        for (int i = 0; i < n; i++)
        {
            int s = 0;
            foreach (var p in parts) if (i < p.Length) s += p[i];
            d[i] = (short)Math.Clamp(s, short.MinValue, short.MaxValue);
        }
        return d;
    }

    static short[] Seq(params short[][] parts) => parts.SelectMany(p => p).ToArray();

    static Dictionary<string, short[]> Bank() => new()
    {
        ["click"] = Tone(900, 700, 0.05, 0.25, 0, 6),
        ["blip"] = Tone(1400, 1400, 0.025, 0.15, 0, 6),
        ["move"] = Mix(Noise(0.12, 0.25, 5, 0.15), Tone(140, 70, 0.12, 0.35, 0, 5)),
        ["hit"] = Mix(Noise(0.18, 0.5, 7, 0.5), Tone(220, 50, 0.18, 0.5, 1, 6)),
        ["crit"] = Mix(Noise(0.22, 0.55, 6, 0.7), Tone(500, 120, 0.22, 0.4, 1, 5), Tone(1000, 1500, 0.15, 0.2, 0, 8)),
        ["hurt"] = Mix(Noise(0.25, 0.45, 5, 0.25), Tone(300, 90, 0.3, 0.5, 2, 4)),
        ["block"] = Mix(Noise(0.1, 0.3, 8, 0.8), Tone(600, 500, 0.1, 0.25, 1, 8)),
        ["heal"] = Seq(Tone(523, 523, 0.08, 0.3, 0, 3), Tone(659, 659, 0.08, 0.3, 0, 3), Tone(784, 784, 0.16, 0.3, 0, 3)),
        ["pickup"] = Seq(Tone(880, 880, 0.06, 0.3, 0, 3), Tone(1175, 1175, 0.12, 0.3, 0, 4)),
        ["scan"] = Tone(300, 1200, 0.35, 0.25, 0, 3),
        ["deny"] = Tone(180, 140, 0.18, 0.35, 1, 5),
        ["alarm"] = Seq(Tone(660, 660, 0.18, 0.35, 1, 2), Tone(440, 440, 0.18, 0.35, 1, 2), Tone(660, 660, 0.18, 0.35, 1, 2), Tone(440, 440, 0.22, 0.35, 1, 3)),
        ["levelup"] = Seq(Tone(523, 523, 0.09, 0.3, 0, 2), Tone(659, 659, 0.09, 0.3, 0, 2), Tone(784, 784, 0.09, 0.3, 0, 2), Tone(1047, 1047, 0.35, 0.3, 0, 3)),
        ["win"] = Seq(Tone(523, 523, 0.12, 0.3, 0, 2), Tone(659, 659, 0.12, 0.3, 0, 2), Tone(784, 784, 0.12, 0.3, 0, 2),
                      Mix(Tone(1047, 1047, 0.6, 0.25, 0, 2), Tone(784, 784, 0.6, 0.2, 0, 2), Tone(659, 659, 0.6, 0.2, 0, 2))),
        ["lose"] = Seq(Tone(392, 392, 0.2, 0.35, 2, 2), Tone(330, 330, 0.2, 0.35, 2, 2), Tone(262, 196, 0.7, 0.35, 2, 2)),
        ["boot"] = Mix(Noise(0.9, 0.3, 2, 0.05), Tone(60, 500, 0.9, 0.35, 0, 1)),
    };

    /// <summary>Pad ambiental de ciencia ficción (Am – F – C – G) de 16 s, diseñado para repetirse sin cortes.</summary>
    static short[] Music()
    {
        const int seconds = 16;
        int n = Rate * seconds;
        var buf = new float[n];
        double[][] chords =
        {
            new[] { 110.0, 164.81, 220.0, 261.63 },
            new[] { 87.31, 130.81, 174.61, 220.0 },
            new[] { 130.81, 196.0, 261.63, 329.63 },
            new[] { 98.0, 146.83, 196.0, 246.94 },
        };
        for (int k = 0; k < 4; k++)
        {
            int start = (k * 4 - 1) * Rate;
            int len = 6 * Rate;
            for (int i = 0; i < len; i++)
            {
                double tl = (double)i / Rate;
                double w = Math.Sin(Math.PI * i / len); w *= w;
                double s = 0;
                foreach (var f in chords[k])
                    s += Math.Sin(2 * Math.PI * f * tl) + 0.6 * Math.Sin(2 * Math.PI * f * 1.004 * tl);
                int idx = ((start + i) % n + n) % n;
                buf[idx] += (float)(s * w * 0.045);
            }
        }
        for (int i = 0; i < n; i++)
            buf[i] += (float)(0.10 * Math.Sin(2 * Math.PI * 55.0 * i / Rate) * (0.7 + 0.3 * Math.Sin(2 * Math.PI * i / (double)n)));
        int[] pattern = { 0, 2, 1, 3, 2, 1, 3, 0 };
        for (int beat = 0; beat < 32; beat++)
        {
            double f = chords[beat / 8][pattern[beat % 8]] * 2;
            int start = beat * Rate / 2;
            int len = (int)(Rate * 1.2);
            for (int i = 0; i < len; i++)
            {
                double env = Math.Exp(-i / (Rate * 0.25));
                buf[(start + i) % n] += (float)(Math.Sin(2 * Math.PI * f * i / Rate) * env * 0.06);
            }
        }
        float peak = 0.001f;
        foreach (var v in buf) peak = Math.Max(peak, Math.Abs(v));
        var data = new short[n];
        for (int i = 0; i < n; i++) data[i] = (short)(buf[i] / peak * 0.55f * 32767);
        return data;
    }
}
