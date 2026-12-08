# Selva Térmica

Monitor de temperaturas y control de ventiladores para Windows, con un PC virtual que se dibuja a partir de tus componentes. Tema industrial biofílico: basalto, verdes de selva valdiviana y rojo volcánico solo para el calor.

Viene configurado para este equipo:

| Posición | Qué es | Control por defecto |
|---|---|---|
| Frontal superior y Frontal inferior | 2 ventiladores de 120 mm al frente de la Thermaltake H200 TG RGB | Curva según el más caliente entre CPU y GPU |
| Trasero | 1 ventilador de 120 mm | Curva según la CPU |
| Radiador H55 | Ventilador del radiador del Corsair H55, arriba | Curva según la CPU |
| Bomba H55 | Bomba del AIO | Fija al 100 %, bloqueada |
| Ventiladores GPU | Ventiladores de la tarjeta de video | Los controla el driver hasta que elijas una curva |

![Panel](docs/capturas/1-panel.png)

| Ventiladores | Componentes |
|---|---|
| ![Ventiladores](docs/capturas/2-ventiladores.png) | ![Componentes](docs/capturas/3-componentes.png) |

## Arquitectura

```
 SelvaTermica.exe (app, sin privilegios)        Avalonia 11 · .NET 8
        │  named pipe "SelvaTermica", JSON por línea
        ▼
 SelvaTermica.Service.exe (servicio, LocalSystem)
   SelvaEngine ── muestreo por clases: CPU/GPU/placa 1 s · RAM 5 s · discos 30 s
              ── FanController: curva, histéresis, rampa, mínimo, 0 rpm con arranque,
                 bomba bloqueada, temperatura crítica, modo seguro, detección de fallas
              ── watchdog: si el bucle se detiene 5 s, devuelve los ventiladores a la BIOS
        │
 LibreHardwareMonitorLib 0.9.6 (MPL 2.0) ── driver PawnIO (firmado)
```

- **Solo el servicio toca el hardware.** La app no pide permisos de administrador. Si la cierras o se cuelga, el control de los ventiladores sigue funcionando.
- **Bajo consumo:**
  - se lee cada tipo de hardware a su propio ritmo;
  - en un ciclo sin nada pendiente no se accede al hardware;
  - las instantáneas se serializan solo si hay una app conectada.
- **El consumo es visible:** el servicio mide su propio uso de CPU y memoria, y la app lo muestra en la cabecera.
- **Al detenerse, el servicio devuelve el control de los ventiladores a la BIOS.** También lo hace el watchdog si el bucle se cuelga.

## Instalación

1. Instala **PawnIO** desde <https://pawnio.eu>. Sin él no hay temperatura de CPU ni control de los cabezales de la placa; la GPU y los discos sí funcionan.
2. Descomprime `SelvaTermica-win-x64.zip`.
3. En PowerShell como administrador, desde esa carpeta:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```
   Agrega `-StartWithWindows` si quieres que la app se abra al iniciar sesión.
4. Abre **Selva Térmica** desde el menú Inicio.

Para desinstalar: `C:\Program Files\SelvaTermica\uninstall.ps1`, como administrador.

Si la app no encuentra el servicio, entra en **modo demostración**: un modelo térmico simulado de este mismo PC, para probar curvas y temas sin tocar nada.

## Primer uso: asignar cada ventilador a su cabezal

Al arrancar, el servicio intenta deducir qué cabezal mueve cada ventilador por los nombres que reporta la placa (`CPU Fan`, `CPU Optional`, `Chassis Fan #n`). Muchas placas solo reportan nombres genéricos (`Fan Control #3`). En ese caso:

1. En **Ventiladores**, elige el ventilador, por ejemplo *Trasero*.
2. Elige un canal en **Canal (cabezal)** y pulsa **Identificar**: ese canal gira al 100 % durante 6 s y los demás bajan al 20 % (la bomba se queda al 100 %).
3. Si el que sonó fue el trasero, ya está asignado. Si no, prueba otro canal.

**Corsair H55:** la bomba suele ir al conector `CPU_FAN` y el ventilador del radiador a `CPU_OPT` u otro cabezal. Comprueba en el manual de tu SKU dónde la conectaste. El servicio nunca baja la bomba del mínimo de seguridad, 100 % por defecto.

## Componentes y fichas técnicas

En **Componentes**, cada pieza tiene una ficha cuyos campos indican de dónde salió cada dato:

- **Catálogo:** incluye la H200 TG RGB y el H55. Puedes agregar fichas propias en `%AppData%\SelvaTermica\catalog\*.json`.
- **Leer ficha:** pega el enlace de la página del fabricante o de una tienda. Se leen las tablas de especificaciones, la lista de definiciones y el JSON-LD de la página.
  - El fabricante pesa más que una tienda.
  - Si dos fuentes igual de confiables no coinciden, el campo queda como **conflicto** y eliges tú.
- **A mano:** lo que escribes siempre gana y ninguna búsqueda lo sobrescribe.
- **PCPartPicker:** no ofrece una API y sus términos prohíben recolectar sus fichas, así que la app no lee sus páginas. Pega el texto que exporta tu lista con **Markup**: se toman solo los nombres de los modelos y se buscan en las otras fuentes.

Las posiciones de ventilador de la caja (3 al frente, 2 arriba y 1 atrás en la H200) se leen de la ficha y forman los huecos del PC virtual.

## Personalización

- **Tema:** `%AppData%\SelvaTermica\theme.json` contiene todos los colores (`Basalto`, `Musgo`, `Coigue`, `Nalca`, `Helecho`, `Liquen`, `Lava`, `Brasa`…) y los umbrales de la escala térmica. Edítalo y pulsa **Ajustes → Recargar tema**.
- **Perfiles:** Silencio, Equilibrado y Rendimiento aplican una curva a cada ventilador, salvo la bomba y la GPU.
- **Configuración completa:** `C:\ProgramData\SelvaTermica\config.json`, con curvas, fuentes, mínimos, histéresis, rampas, límites de seguridad e intervalos.

## Desarrollo

```bash
dotnet test tests/Selva.Tests                                    # pruebas del núcleo, el servicio y las fichas
dotnet run --project src/Selva.App -- --demo                     # app con datos simulados
dotnet run --project src/Selva.Service -- --simulate             # servicio simulado (en Linux siempre lo es)
dotnet run --project tools/Selva.Snap -- screenshots             # captura cada pestaña sin pantalla
./scripts/publish.sh                                             # paquete Windows x64 autocontenido
```

| Proyecto | Contenido |
|---|---|
| `src/Selva.Core` | Modelos, motor, controlador, IPC, fichas y catálogo. Sin dependencias de Windows. |
| `src/Selva.Hardware.Lhm` | Backend real sobre LibreHardwareMonitorLib. |
| `src/Selva.Service` | Servicio de Windows. |
| `src/Selva.App` | Interfaz Avalonia: PC virtual, editor de curvas, fichas, ajustes. |
| `tests/Selva.Tests` | xUnit. |
| `tools/Selva.Snap` | Capturas headless para revisar la interfaz. |

## Límites conocidos

- Se probó contra el backend simulado. Con hardware real depende de que LibreHardwareMonitor soporte el chip Super I/O de tu placa y tu GPU.
- **Ventiladores de GPU:** el control depende del driver. Algunas tarjetas antiguas no aceptan control por software; en ese caso deja el modo «BIOS / driver».
- **Portátiles:** sus ventiladores dependen del controlador embebido de cada fabricante y no están soportados.
- **Antitrampas:** algunos sistemas antitrampas de juegos pueden objetar drivers de acceso a hardware. PawnIO está firmado y limita lo que expone, pero conviene comprobarlo con tus juegos.

## Licencias

- Código de Selva Térmica: MIT.
- LibreHardwareMonitorLib: MPL 2.0.
- Avalonia: MIT.
- Saira Semi Condensed e Inter: SIL Open Font License 1.1 (`src/Selva.App/Assets/Fonts`).
