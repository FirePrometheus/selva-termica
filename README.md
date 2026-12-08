# Selva Térmica

Monitor de temperaturas y control de ventiladores para Windows, con un PC virtual que se dibuja a partir de tus componentes. Tema industrial biofílico: basalto, verdes de selva valdiviana y rojo volcánico solo para el calor.

## Descargar

### [⬇ Descargar el instalador (última versión)](https://github.com/FirePrometheus/selva-termica/releases/latest/download/SelvaTermica-Setup.exe)

Windows 10 u 11 de 64 bits. Antes de abrirlo:

1. Instala el driver **PawnIO** desde <https://pawnio.eu>. Sin él no hay temperatura de CPU ni control de los ventiladores de la placa.
2. Abre `SelvaTermica-Setup.exe`. El instalador no está firmado, así que Windows puede mostrar «Windows protegió su PC»: pulsa **Más información → Ejecutar de todas formas**.
3. Acepta el permiso de administrador. Al terminar, el servicio ya está en marcha y **Selva Térmica** queda en el menú Inicio.

Versiones anteriores y el `.zip` portátil: [Releases](https://github.com/FirePrometheus/selva-termica/releases).

Viene configurado para este equipo:

| Posición | Qué es | Control por defecto |
|---|---|---|
| Radiador H55 | Ventilador del radiador del Corsair H55, en el hueco frontal superior, mete aire | Curva según la CPU |
| Frontal inferior | Ventilador de 120 mm al frente, mete aire | Curva según el más caliente entre CPU y GPU |
| Techo delantero y Techo trasero | 2 ventiladores en el techo de la Thermaltake H200 TG RGB, sacan aire | Curva según el más caliente entre CPU y GPU |
| Bomba H55 | Bomba del AIO | Fija al 100 %, bloqueada |
| Ventiladores GPU | Ventiladores de la tarjeta de video | Los controla el driver hasta que elijas una curva |

No hay ventilador trasero. Si cambias el armado, edita cada ventilador en **Ventiladores** (nombre, posición y canal).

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

1. Instala **PawnIO** desde <https://pawnio.eu>. Sin él no hay temperatura de CPU ni control de los cabezales de la placa; la GPU y los discos sí funcionan. Si falta, el instalador te ofrece abrir su página.
2. Descarga y abre el [instalador de la última versión](https://github.com/FirePrometheus/selva-termica/releases/latest/download/SelvaTermica-Setup.exe). Windows pide permiso de administrador una vez; no hace falta PowerShell.
3. El instalador copia todo a `C:\Program Files\SelvaTermica`, registra y arranca el servicio, y crea el acceso en el menú Inicio. Opcional: abrir la app al iniciar sesión y acceso en el escritorio.

Para desinstalar: **Configuración → Aplicaciones → Selva Térmica → Desinstalar**. Al detenerse, el servicio devuelve los ventiladores a la BIOS. Tu configuración queda en `C:\ProgramData\SelvaTermica`.

También existe el paquete `.zip` con `install.ps1`, para instalar desde PowerShell como administrador.

**No necesitas la aplicación LibreHardwareMonitor.** Selva Térmica trae su biblioteca dentro del servicio. Si la tienes abierta, ciérrala: dos programas que controlan los mismos ventiladores se pisan. Puedes desinstalarla; PawnIO sí debe quedar instalado.

Si la app no encuentra el servicio, entra en **modo demostración** con una franja roja arriba: todo lo que muestra es simulado (temperaturas, ventiladores y cabezales), no tu PC. Sigue intentando conectarse cada 3 s y cambia sola a los datos reales cuando el servicio esté listo.

## Primer uso: asignar cada ventilador a su cabezal

Al arrancar, el servicio deduce qué cabezal mueve cada ventilador por los nombres que reporta la placa (`CPU Fan`, `CPU Optional`, `AIO Pump`, `Chassis Fan #n`) y prefiere los cabezales que están girando. En **Ventiladores → Cabezales de la placa** ves cada cabezal con sus rpm y a qué ventilador está asignado:

- **«→ Trasero · sin giro»**: ese cabezal está en 0 rpm; casi siempre está vacío y el ventilador está en otro.
- **«libre · girando»**: ahí hay un ventilador que no está asignado a nada.

**Reasignar según giro** mueve los ventiladores de cabezales en 0 rpm a los que giran; **Deshacer** vuelve a los canales de antes. Un cabezal a más de 3000 rpm nunca se asigna solo a un ventilador de caja, porque probablemente es una bomba: si un ventilador de caja gira así, la app te avisa para que lo compruebes con **Identificar**. Entre ventiladores parecidos el orden es una suposición, así que confirma cada uno:

1. Elige el ventilador, por ejemplo *Trasero*, y su **Canal (cabezal)**.
2. Pulsa **Identificar**: ese canal gira al 100 % durante 6 s y los demás bajan al 20 % (la bomba se queda al 100 %).
3. Si sonó el trasero, quedó bien. Si no, prueba otro canal.

Las rpm dicen qué cabezal tiene algo conectado y qué tan rápido gira, pero no dónde está ese ventilador dentro de la caja: eso sólo lo confirma **Identificar**. Al arrancar, el servicio corrige dos casos peligrosos y los muestra en la franja de avisos:

- **Ventilador del chipset** (`Chipset Fan`, en placas X570): es parte de la placa y gira a más de 4000 rpm. Nunca se asigna a un ventilador de caja y queda en manos de la BIOS.
- **Bomba sin cabezal**: si la bomba quedó sin asignar o en un cabezal a 0 rpm, toma el cabezal que gira como una bomba (más de 3000 rpm; primero `AIO Pump`, luego `CPU Fan`), aunque lo tuviera un ventilador de caja.

Si un ventilador sigue en 0 rpm y no hay cabezales libres girando, probablemente está conectado a un hub, a la fuente (Molex/SATA) o al controlador RGB de la caja: ahí la placa no puede leerlo ni controlarlo.

Al actualizar desde la 0.2 o anterior, tu configuración pasa sola a este armado: el radiador queda en el conector que tenía «Frontal superior», el frontal inferior conserva el suyo y los ventiladores del techo y la bomba se asignan a los conectores que estén girando. Confírmalos con **Identificar**.

**Corsair H55:** la bomba suele ir al conector `CPU_FAN` (o `AIO_PUMP`) y el ventilador del radiador a `CPU_OPT` u otro cabezal. El servicio nunca baja la bomba del mínimo de seguridad, 100 % por defecto. El radiador del H55 mide 120 mm.

## Componentes y fichas técnicas

En **Componentes**, cada pieza tiene una ficha cuyos campos indican de dónde salió cada dato:

- **Detectado en este PC:** en el primer arranque, el servicio lee de Windows (WMI/SMBIOS) y de los sensores el procesador, la placa base y su BIOS, la tarjeta de video con su memoria y driver, la RAM (un componente por tipo de módulo, con sus ranuras) y cada disco físico con sus letras de unidad. Los agrega a tu lista y guarda el inventario en `C:\Program Files\SelvaTermica\datos\equipo.json`. Para repetirlo: **Detectar componentes de este PC**. La caja, el AIO y los ventiladores no tienen conexión de datos con el PC, así que esos se agregan a mano o desde el catálogo.

- **Catálogo:** incluye la H200 TG RGB, el H55 y la GeForce GTX 970 (especificación de referencia de NVIDIA). Puedes agregar fichas propias en `%AppData%\SelvaTermica\catalog\*.json`.
- **Leer ficha:** pega el enlace de la página del fabricante o de una tienda. Se leen las tablas de especificaciones, la lista de definiciones y el JSON-LD de la página.
  - El fabricante pesa más que una tienda.
  - Si dos fuentes igual de confiables no coinciden, el campo queda como **conflicto** y eliges tú.
- **A mano:** lo que escribes siempre gana y ninguna búsqueda lo sobrescribe.
- **PCPartPicker:** no ofrece una API y sus términos prohíben recolectar sus fichas, así que la app no lee sus páginas. Pega el texto que exporta tu lista con **Markup**: se toman solo los nombres de los modelos y se buscan en las otras fuentes.

Las posiciones de ventilador de la caja (3 al frente, 2 arriba y 1 atrás en la H200) se leen de la ficha y forman los huecos del PC virtual.

## Personalización

- **Tema:** `%AppData%\SelvaTermica\theme.json` contiene todos los colores (`Basalto`, `Musgo`, `Coigue`, `Nalca`, `Helecho`, `Liquen`, `Lava`, `Brasa`…) y los umbrales de la escala térmica. Edítalo y pulsa **Ajustes → Recargar tema**.
- **Perfiles:** Silencio, Equilibrado y Rendimiento aplican una curva a cada ventilador, salvo la bomba y la GPU.
- **Suavizado:** cada ventilador promedia su temperatura de referencia (6 s por defecto). Los Ryzen saltan 10 °C en un segundo con carga liviana; sin suavizado, los ventiladores suben y bajan con cada salto.
- **Temperatura crítica:** tiene que mantenerse 3 s antes de llevar todo al 100 %. Para un Ryzen 3000 conviene dejarla en 90–95 °C: su límite (TjMax) es 95 °C y él mismo baja la frecuencia al llegar.
- **Animación del PC virtual:** solo corre con la ventana al frente; minimizada o detrás de otra se detiene del todo. Redibujar sin parar impide que los núcleos entren en reposo profundo. Cerrar la ventana no detiene el control: lo hace el servicio.
- **Configuración completa:** `C:\ProgramData\SelvaTermica\config.json`, con curvas, fuentes, mínimos, histéresis, rampas, límites de seguridad e intervalos.

## Desarrollo

```bash
dotnet test tests/Selva.Tests                                    # pruebas del núcleo, el servicio y las fichas
dotnet run --project src/Selva.App -- --demo                     # app con datos simulados
dotnet run --project src/Selva.Service -- --simulate             # servicio simulado (en Linux siempre lo es)
dotnet run --project tools/Selva.Snap -- screenshots             # captura cada pestaña sin pantalla
./scripts/publish.sh                                             # paquete Windows x64 autocontenido (.zip)
pwsh scripts/publish.ps1                                         # en Windows: .zip e instalador .exe (requiere Inno Setup 6)
```

| Proyecto | Contenido |
|---|---|
| `src/Selva.Core` | Modelos, motor, controlador, IPC, fichas y catálogo. Sin dependencias de Windows. |
| `src/Selva.Hardware.Lhm` | Backend real sobre LibreHardwareMonitorLib. |
| `src/Selva.Service` | Servicio de Windows. |
| `src/Selva.App` | Interfaz Avalonia: PC virtual, editor de curvas, fichas, ajustes. |
| `tests/Selva.Tests` | xUnit. |
| `tools/Selva.Snap` | Capturas headless para revisar la interfaz. |
| `installer` | Script de Inno Setup del instalador `.exe`. |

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
