# ENGINEERING REVIEW — NEXUS

**Proyecto:** NEXUS  
**Repositorio:** `Benjipacheco69/NEXUS`  
**Alcance:** MISIÓN 01 — Technical Assessment y MISIÓN 03 — Infrastructure Request  
**Base revisada:** contenido del proyecto `Nexus.WinForms` y documentación existente en `docs/`.

> **Criterio de revisión:** este documento distingue entre funciones verificadas en el código, elementos documentados como propuesta y mejoras todavía pendientes. No se presenta SQL Server como una integración ya implementada.

---

# MISIÓN 01 — Technical Assessment

## 1. Lógica de programación: variables y condicionales

**Ubicación:** `Nexus.WinForms/Form1.cs`, método constructor de `GameSession`, líneas 317–323.

```csharp
public GameSession(string name, int age, int energy, int stability, Archetype role)
{
    if (age < 18 || energy < 30 || stability < 40)
        throw new ArgumentException(
            "Requisitos: edad >= 18, energía >= 30 y estabilidad >= 40.");

    Name = name;
    Role = role;
    Energy = Math.Min(100, energy);
    Stability = Math.Min(100, stability);
}
```

**Qué hace:** valida los requisitos mínimos para crear una sesión. Si la edad, energía o estabilidad están por debajo de los valores permitidos, lanza una excepción. Después asigna los datos del jugador y limita energía y estabilidad a un máximo de 100.

**Importancia en NEXUS:** evita iniciar sesiones con parámetros inválidos y mantiene los límites de los recursos del personaje.

## 2. Arreglos o colecciones

**Ubicación:** `Nexus.WinForms/Form1.cs`, clase `GameSession` y método `Generate()`, líneas 232 y 355–380.

```csharp
public Cell[,] Map { get; } = new Cell[N, N];

void Generate()
{
    while (true)
    {
        for (int r = 0; r < N; r++)
            for (int c = 0; c < N; c++)
                Map[r, c] = new Cell();

        Map[0, 0].Type = Zone.Extraccion;
        Map[N - 1, N - 1].Type = Zone.Anomalia;

        var free = new List<(int r, int c)>();

        for (int r = 0; r < N; r++)
            for (int c = 0; c < N; c++)
                if (!(r == 0 && c == 0) &&
                    !(r == N - 1 && c == N - 1))
                    free.Add((r, c));

        Shuffle(free);

        const int walls = 7;
        for (int i = 0; i < walls; i++)
            Map[free[i].r, free[i].c].Type = Zone.Obstaculo;

        if (!Connected()) continue;

        var rest = free.Skip(walls).ToList();
        int idx = 0;

        void Put(Zone z, int count)
        {
            for (int k = 0; k < count && idx < rest.Count; k++, idx++)
                Map[rest[idx].r, rest[idx].c].Type = z;
        }

        Put(Zone.Registro, 4);
        Put(Zone.Santuario, 2);
        Put(Zone.Mercader, 1);
        Put(Zone.Cofre, 5);
        Put(Zone.Enemigo, 9);
        Put(Zone.Trampa, 4);
        break;
    }
}
```

**Qué hace:** utiliza una matriz bidimensional de objetos `Cell` para representar el mapa y una lista de coordenadas para administrar las posiciones disponibles. Los ciclos inicializan las celdas y distribuyen zonas. La generación vuelve a intentarse si el mapa no cumple la condición de conectividad.

**Importancia en NEXUS:** permite construir mapas de forma procedural y distribuir obstáculos, enemigos, cofres y otras zonas sin fijar manualmente cada posición.

## 3. Programación orientada a objetos

**Ubicación:** `Nexus.WinForms/Form1.cs`, clase `GameSession`, desde la línea 200.

```csharp
internal sealed class GameSession
{
    public const int N = 7;
    public const int MaxItems = 8;

    public Cell[,] Map { get; } = new Cell[N, N];
    public string Name { get; }
    public Archetype Role { get; }

    public int Level { get; private set; } = 1;
    public int Xp { get; private set; }
    public int TotalXp { get; private set; }
    public int Energy { get; private set; }
    public int MaxEnergy { get; private set; } = 100;
    public int Stability { get; private set; }
    public int MaxStability { get; private set; } = 100;
    public int Atk { get; private set; } = 10;
}
```

**Qué hace:** define una clase que concentra el estado de una sesión: mapa, nombre, arquetipo, nivel, experiencia, energía, estabilidad y ataque. Las propiedades con `private set` limitan la modificación directa desde otras clases.

**Importancia en NEXUS:** encapsula los datos de la partida y organiza el estado del videojuego en una entidad con responsabilidades definidas.

## 4. Formularios y eventos en Windows Forms

**Ubicación:** `Nexus.WinForms/Form1.cs`, constructor de `MenuScreen`, líneas 2655–2666.

```csharp
public MenuScreen(Action onStart, Action onHelp, Action onQuit)
{
    SetStyle(
        ControlStyles.UserPaint |
        ControlStyles.AllPaintingInWmPaint |
        ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.ResizeRedraw, true);

    var start = new NexusButton
    {
        Text = "INICIAR NUEVA INMERSIÓN   ›",
        Primary = true,
        Height = 56
    };
    start.Click += (_, _) => onStart();

    var help = new NexusButton { Text = "CÓMO JUGAR" };
    help.Click += (_, _) => onHelp();

    bSound = new NexusButton();
    UpdateSoundText();
    bSound.Click += (_, _) =>
    {
        Sfx.Toggle();
        UpdateSoundText();
    };

    var quit = new NexusButton { Text = "CERRAR SISTEMA" };
    quit.Click += (_, _) => onQuit();
}
```

**Qué hace:** construye el menú visual y asocia eventos `Click` a los botones para iniciar el juego, abrir la ayuda, activar o desactivar el sonido y cerrar la aplicación.

**Importancia en NEXUS:** permite que el jugador controle las funciones principales desde la interfaz gráfica. Los eventos conectan las acciones del usuario con el comportamiento de la aplicación.

## 5. Integración de C# con SQL Server

**Estado:** pendiente de implementación; no existe actualmente una conexión funcional a SQL Server en el proyecto revisado.

**Ubicación documental relacionada:** `docs/modelo-de-datos-propuesto.md` y `docs/analisis-tecnico.md`.

La documentación del repositorio propone un modelo relacional con las entidades:

- `Jugador`
- `Partida`
- `CeldaPartida`
- `ObjetivoPartida`
- `ItemCatalogo`
- `InventarioPartida`
- `EncuentroPartida`

**Qué permitiría:** guardar y recuperar la información del jugador, el estado de la partida, el mapa, los objetivos, el inventario y los encuentros activos.

**Importancia en NEXUS:** la persistencia permitiría continuar una partida después de cerrar la aplicación. Actualmente el estado se mantiene en memoria durante la ejecución y se pierde al cerrar el programa.

**Mejora pendiente:** crear la base de datos, incorporar el proveedor `Microsoft.Data.SqlClient`, configurar una conexión segura e implementar repositorios y operaciones transaccionales de guardado y recuperación. Hasta completar estos pasos, SQL Server debe considerarse una propuesta y no una funcionalidad existente.

---

# MISIÓN 03 — Infrastructure Request

## Solicitud preliminar de infraestructura para NEXUS

**Plataforma de virtualización solicitada:** Proxmox VE.  
**Propósito:** preparar una máquina virtual para alojar la futura base de datos de NEXUS. La aplicación Windows Forms continuará ejecutándose en los equipos de los usuarios.

### 1. Componentes que necesitan instalarse en el servidor

Para la etapa de persistencia se solicita instalar:

- Microsoft SQL Server como motor de base de datos.
- Herramientas de administración y mantenimiento de SQL Server.
- Los componentes necesarios para recibir conexiones de la aplicación cliente.

La aplicación gráfica NEXUS no necesita instalarse en esta máquina virtual: se ejecuta localmente en Windows.

### 2. Sistema operativo y software

| Componente | Propuesta |
|---|---|
| Sistema operativo de la VM | Windows Server 2022 |
| Motor de base de datos | Microsoft SQL Server 2022 Express |
| Administración | SQL Server Management Studio (SSMS) |
| Acceso desde C# | Microsoft.Data.SqlClient |
| Aplicación cliente | NEXUS WinForms sobre .NET 10 para Windows |

Estas tecnologías son una propuesta para la futura implementación. No significa que ya estén instaladas o configuradas en el repositorio.

### 3. Recursos solicitados

| Recurso virtual | Cantidad solicitada |
|---|---:|
| vCPU | 2 |
| RAM | 4 GB |
| Almacenamiento | 60 GB |

**Justificación del dimensionamiento:** es una configuración inicial para un proyecto académico y una carga reducida de usuarios y partidas. El almacenamiento se destina al sistema operativo, motor de base de datos y datos iniciales. Las copias de seguridad deberán planificarse en un destino separado. Los recursos se pueden ampliar si las pruebas de carga o el crecimiento de los datos lo requieren.

### 4. Motor de base de datos y versión

Se solicita **Microsoft SQL Server 2022 Express**.

El repositorio no utiliza actualmente un motor de base de datos; esta versión se plantea como tecnología objetivo para implementar el modelo relacional documentado. La edición Express es una opción inicial para un entorno pequeño; sus límites de capacidad deberán considerarse si el proyecto crece.

### 5. Conexión de usuarios y aplicaciones

La aplicación NEXUS instalada en cada equipo Windows se conectará al servidor mediante una red local o una VPN autorizada.

La comunicación se realizará desde C# mediante `Microsoft.Data.SqlClient` hacia la instancia de SQL Server. Se propone:

- Asignar una dirección IP privada estable a la VM.
- Habilitar TCP/IP en SQL Server.
- Permitir el puerto configurado de SQL Server únicamente desde los equipos o segmentos autorizados.
- Utilizar credenciales y permisos de mínimo privilegio.
- Proteger la conexión y no publicar el puerto de la base de datos directamente en Internet.

### 6. Justificación general de los recursos

NEXUS es una aplicación de escritorio. Por ello, el servidor no necesita ejecutar el videojuego ni procesar sus gráficos; su función propuesta es centralizar la persistencia de jugadores y partidas.

Dos vCPU, 4 GB de RAM y 60 GB de almacenamiento constituyen una solicitud inicial moderada para pruebas y uso académico. La asignación definitiva queda sujeta a la revisión del docente y a las políticas de recursos del entorno Proxmox.

---

## Resumen de la solicitud a Proxmox

| Elemento | Solicitud NEXUS |
|---|---|
| Cantidad de máquinas virtuales | 1 |
| Sistema operativo | Windows Server 2022 |
| vCPU | 2 |
| RAM | 4 GB |
| Disco | 60 GB |
| Software principal | SQL Server 2022 Express |
| Acceso cliente | Red local o VPN autorizada |
| Finalidad | Persistencia futura de jugadores y partidas |

## Estado técnico al momento de esta revisión

| Componente | Estado |
|---|---|
| Aplicación C# Windows Forms | Presente en el proyecto |
| Lógica de sesión y generación del mapa | Presente en el código |
| Menú y eventos de interfaz | Presentes en el código |
| Modelo relacional de datos | Documentado como propuesta |
| Conexión funcional a SQL Server | Pendiente |
| Guardado y recuperación de partidas | Pendiente |
| Máquina virtual Proxmox | Solicitud preliminar; no confirmada |

## Conclusión

La revisión identifica lógica de programación, colecciones, programación orientada a objetos y eventos de Windows Forms en el código de NEXUS. La integración con SQL Server y la infraestructura de servidor son etapas futuras.

La solicitud a Proxmox propone una máquina virtual Windows Server 2022 con 2 vCPU, 4 GB de RAM y 60 GB de almacenamiento para alojar SQL Server 2022 Express. La asignación y la implementación quedan sujetas a la autorización docente.
