# NEXUS — versión WinForms (H3 / v2.0)

Todo el código del juego está en **Form1.cs** (más `Form1.Designer.cs` y `Program.cs`).

## Cómo ejecutarlo
```
cd Nexus.WinForms
dotnet run
```
Requiere Windows y .NET 10 SDK (`net10.0-windows`).

## Qué incluye
- **Intro cinemática** de NEXUS (terminal tipeada, warp de estrellas, logo con glitch). Cualquier tecla o clic la omite.
- **Menú animado**, registro de cadete con **3 arquetipos**: Vanguardia, Técnico y Explorador.
- **Mapa 2D de vista cenital**: salas, pasillos, puertas, paredes, niebla de guerra, cámara que sigue al cadete,
  sprites por tipo de zona, flecha hacia el objetivo y minimapa. El sector (7×7) se genera distinto en cada partida.
- **Combate por turnos** con escena propia, sprites animados, intenciones del enemigo (se revelan con ANALIZAR),
  críticos, esquivas, guardia, habilidades con enfriamiento y jefe con dos fases.
- Progresión (niveles con mejoras a elegir), mercader con fragmentos, 7 tipos de objetos, registros de IRIS (historia),
  puntuación y rango final (S/A/B/C/D).
- **Audio original** generado por código: música ambiental en bucle y efectos (sin archivos externos). Botón SONIDO.

## Controles
WASD / flechas o clic en sala adyacente · A atacar · D defender · F habilidad · Q analizar · R descansar ·
X huir · M mercader · 1-8 objetos · ESC menú.

## Reglas heredadas del protocolo H3
Edad ≥ 18, energía ≥ 30, estabilidad ≥ 40. Objetivos: llegar a la anomalía, encontrar el núcleo, sobrevivir al Guardián y regresar a (0,0).
