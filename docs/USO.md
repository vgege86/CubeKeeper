# Uso diario de CubeKeeper

Qué hace cada página del panel y cómo se usa. Instalación: [TRUENAS.md](TRUENAS.md) · Problemas:
[PROBLEMAS.md](PROBLEMAS.md).

En el móvil, el menú se pliega tras el botón **Menú** de arriba. Desde `https://cubekeeper.alucard86.fyi` se puede
instalar como app: en Chrome, **⋮ → Instalar aplicación** (o «Añadir a pantalla de inicio»); en el iPhone, Safari →
**Compartir → Añadir a pantalla de inicio**. Se abre sin la barra del navegador. (Hace falta entrar por https: por
`http://192.168.1.21:8765` solo se puede añadir como acceso directo.)

Hay dos tipos de usuario del panel:

- **Administrador:** todo.
- **Operador:** Panel, Jugadores, Familia, Juego y Mapa. Puede arrancar y parar el servidor, pero no cambiar ajustes,
  versiones, mundos, accesos ni usuarios.

---

## Panel

Estado del servidor (arrancar, parar, reiniciar), quién está jugando, versión de BDS y cómo conectarse (en PC con
la dirección y el puerto; en la Xbox, desde Amigos con MCXboxBroadcast
([XBOX.md](XBOX.md#opción-1-amigos-con-mcxboxbroadcast-recomendada)) o con BedrockConnect
([XBOX.md](XBOX.md#opción-2-destacados-con-bedrockconnect))).

### Recursos

Memoria y CPU que usa el servidor, con gráficas de la última hora, 6 h o 24 h (se miden cada 30 s y se pierden al
reiniciar la app). La memoria del contenedor se compara con su límite (4 GB en el YAML). Si pasa del 90 % un rato,
llega un aviso: reinicia el servidor, activa el reinicio programado o sube el límite de la app en TrueNAS. Si lo
alcanzara, el sistema cerraría el servidor de golpe. Si la app no tiene límite, el aviso llega cuando al NAS le queda menos del 10 % de
memoria libre. También avisa si el servidor lleva 5 minutos seguidos por encima del 90 % de CPU (el juego irá a
tirones: suele ser una granja con muchos animales u objetos). Son avisos de «Fallos de mantenimiento».

### Reinicio programado

Reinicia el servidor cada día a la hora elegida (desactivado hasta que lo actives). Avisa por el chat a los minutos que
pongas en **Avisos** (por defecto 30, 15, 5 y 1; si lo configuraste antes, cámbialo a `30,15,5,1`).

- **«Esperar a que no quede nadie jugando» marcada** (por defecto): si a la hora hay alguien dentro, no reinicia hasta
  que salgan todos. Mientras tanto lo recuerda por el chat cada 10 minutos, y en el Panel sale «Pendiente». En cuanto
  no queda nadie, reinicia. Si después de 20 horas sigue habiendo gente, lo deja para el día siguiente. Los avisos
  previos solo se mandan si hay alguien conectado.
- **Sin marcar:** reinicia a la hora aunque haya alguien jugando, después de los avisos.

No reinicia si el servidor está parado o hay una copia o actualización en marcha. Elige una hora distinta de la del mapa nocturno
(04:15) y de la comprobación de versiones (05:00): por ejemplo 05:30.

### Versión de BDS

Con la versión fijada (al principio, la de `CUBEKEEPER_BDS_VERSION`), CubeKeeper instala exactamente esa y no
actualiza solo. Cuando Mojang publica una más nueva, te llega un aviso al móvil y en el Panel aparece el botón
**Instalar x.y.z**: hace una copia del mundo, instala, comprueba que arranca y, si no, vuelve sola a la anterior. Si
va bien, esa versión queda fijada desde el panel; no hace falta tocar la app de TrueNAS. **Volver a la versión
anterior** reinstala la de antes sin descargarla (y también queda fijada).

El Panel dice si la versión fijada viene de la variable o del panel. Si cambias la variable a otra distinta de la
fijada desde el panel, manda la del panel hasta que pulses **Usar la de la variable**.

Antes de instalar una versión nueva, mira que la Xbox ya tenga esa versión del juego: si el servidor va por delante,
la Xbox no puede entrar (error «Terracotta» o «versión desactualizada»). El mismo día que se actualice la Xbox con un
protocolo nuevo, actualiza también MCXboxBroadcast o BedrockConnect si los usas
([XBOX.md](XBOX.md#opción-1-amigos-con-mcxboxbroadcast-recomendada)).

Sin versión fijada, la comprueba cada día a las 05:00 y, si hay una nueva, avisa por el chat a los 5 y 1 minutos y
actualiza.

Las versiones nuevas de BDS suelen traer arreglos de seguridad: conviene no quedarse muy atrás.

## Jugadores

Quién está conectado (con su XUID), las últimas sesiones y el tiempo jugado. **Comprobar** pregunta al servidor la
lista real por si algo se ha desincronizado.

**Tiempo de juego:** gráfica de columnas por día de los últimos 7, 14 o 30 días, con un color por jugador (siempre el
mismo), y una tabla con el total, los días jugados y la media por día jugado. «Ver como tabla» da los mismos datos
día a día. Pasando el ratón por una columna se ve el detalle.

## Acceso

- **Abierto:** entra cualquiera con cuenta de Xbox.
- **Solo aprobados:** solo los de la lista. Para añadir a alguien, activa la **inscripción** unos minutos y que intente
  entrar: le expulsa con «Solicitud enviada» y aparece en Solicitudes para aprobarlo como visitante, miembro u operador.
- **Bloquear** expulsa al jugador cada vez que entra.
- **Desde el aviso del móvil:** si en Avisos está puesta la dirección del panel, el aviso de solicitud trae los botones
  **Aprobar (visitante)** y **Rechazar**. Valen 30 minutos y una sola vez. El móvil tiene que estar en casa o en la VPN
  (es él quien llama al panel). Si aprobaste como visitante y quieres darle más permisos, cámbialo en Acceso.

Los jugadores se identifican por su XUID, no por el nombre: cambiar de gamertag no les quita el acceso.

## Familia

Por jugador: franjas de horario permitidas y tiempo máximo al día. Avisa por el chat a los 5 y 1 minutos y luego
expulsa con el motivo. **+15 min** da tiempo extra solo para hoy. «Últimos 7 días» muestra cuánto ha jugado.

## Juego

Hora, clima, mensaje a todos, expulsar a alguien y reglas del juego (conservar inventario, ciclo de día, etc.). Los
cambios se aplican al momento, sin reiniciar.

## Dónde están

Un mapa visto desde arriba (norte arriba) con quién está conectado, hacia dónde mira y los sitios guardados. Se
actualiza cada 5 segundos y tiene pestañas para Superficie, Nether y End. Lo pueden usar todos los usuarios del panel.

- **Llevar a alguien**: en la tabla de jugadores, elegir un sitio guardado o «junto a» otro jugador y pulsar Llevar.
- **Guardar un sitio**: «Guardar dónde está» un jugador, con un nombre (por ejemplo, Casa). Los sitios son de cada mundo.
  También se pueden añadir escribiendo las coordenadas, y borrar.
- **Llevar a todos**: lleva a la vez a todos los conectados a un sitio guardado (a casa, a la hora de cenar).
- **Dónde se quedaron**: dónde estaba cada uno al desconectarse, por si alguien no encuentra su casa. «Ver en el mapa»
  lo marca y deja las coordenadas puestas para llevar allí a alguien.
- **Llevar a unas coordenadas**: tocar el mapa rellena X y Z (o escribirlas). Sin altura, le deja de pie sobre el suelo
  (solo en la superficie). Con altura, el juego no le mueve si en ese punto hay bloques, para que no acabe dentro de
  una pared.

El panel pregunta las posiciones desde un solo sitio para todos: cada 5 segundos mientras alguien tiene la página
abierta y cada 30 si no (para saber dónde se quedó cada uno). Esas consultas no se apuntan en la Consola, para no
llenarla.

## Mundos

Crear, cambiar, importar (`.mcworld`), descargar y borrar mundos. Cambiar o borrar hace antes una copia del mundo
activo.

Debajo del nombre de cada mundo sale su **semilla** (leída de su `level.dat`) con un botón **Copiar**, para crear el
mismo mundo en otro sitio (en la consola o el móvil, o en **Crear un mundo**) o buscarlo en un mapa de semillas. Un
mundo que aún no se ha creado (porque el servidor no ha arrancado con él) no tiene semilla todavía.

### Mundo de pruebas

**Ir al mundo de pruebas** cambia a un mundo plano en creativo (`CubeKeeper pruebas`) para probar construcciones y
mecanismos sin tocar el de verdad: con trucos, siempre de día, sin lluvia, sin monstruos, sin fuego que se extienda y
sin perder nada al morir (las reglas se vuelven a aplicar cada vez que arranca). Al entrar se guardan los ajustes del
mundo de siempre (modo, dificultad, semilla, trucos…) y **Volver a «…»** los deja como estaban. Como cualquier cambio
de mundo, hace una copia y reinicia el servidor. Lo construido se conserva para la próxima vez; para empezar de cero,
borra el mundo de pruebas desde la tabla (cuando no esté en uso).

Para usar el bloque de estructuras hace falta ser operador (permiso «Operador» en Acceso).

### Estructuras: llevar una construcción al mundo principal

1. En el mundo de pruebas, guárdala de una de estas dos formas (sección **Estructuras**, con el servidor en marcha y
   tú dentro):
   - **Darme un bloque de estructuras**: te lo pone en el inventario. Ponlo junto a la construcción, modo **Guardar**,
     un nombre (por ejemplo `granja`), ajusta el tamaño viendo el contorno y pulsa **Guardar**. Hace falta creativo
     (el mundo de pruebas ya lo está) y ser operador.
   - **Sin bloque**: ponte en una esquina de abajo y pulsa **Esquina 1: donde estoy**; ve a la contraria y pulsa
     **Esquina 2**; ajusta el alto si hace falta, ponle nombre y **Guardar**. La guarda el servidor.
2. En el panel, sección **Estructuras** (pulsa **Actualizar**): aparece como `mystructure:granja`. **Llevar a otro mundo…** → elige el mundo
   (por defecto, al que se vuelve) y el nombre → **Llevar**. Se guarda antes una copia de ese mundo.
3. Vuelve al mundo de siempre (o reinicia, si ya estabas en él): la estructura está en el paquete «Estructuras de
   CubeKeeper», activado en ese mundo.
4. En el juego, ponte donde la quieras y mira hacia ese lado. En el panel, **Colocar…** en la estructura → tu jugador,
   giro y espejo → **Colocar delante**. Queda delante de ti, a la altura de los pies y centrada. No hace falta modo
   creativo ni trucos: lo hace el servidor. Antes guarda lo que había en ese hueco, y **Deshacer** lo deja como estaba
   (hasta que se reinicie el servidor).
5. Si prefieres ver el contorno antes de colocarla, **Solo el bloque configurado** pone delante de ti un bloque de
   estructuras en modo Cargar con el nombre y el tamaño ya puestos. Ábrelo (hace falta creativo y ser operador),
   ajusta posición, giro y espejo y pulsa **Cargar**. En supervivencia, un botón o una antorcha de redstone junto al
   bloque la carga tal cual.

Las estructuras guardadas en un mundo también se pueden **Colocar…** en ese mismo mundo sin llevarlas a ninguna parte
(por ejemplo, para copiar una construcción en el mundo de pruebas).

También se pueden **descargar** como `.mcstructure` (para guardarlas o pasarlas a otra persona) y **subir**
`.mcstructure` bajados de Internet. CubeKeeper solo lee la base de datos del mundo de origen; en el de destino no la
toca: la estructura se coloca desde el juego.

Al **Colocar…**, la vista previa se gira y se refleja con el giro y el espejo elegidos, para ver cómo quedará antes de
ponerla (vista desde el sureste: el norte queda arriba a la derecha).

Cada estructura lleva una **vista previa** pequeña (un dibujo isométrico con un color por tipo de bloque, sin
texturas) para reconocerla sin entrar en el juego.

## Biblioteca

Estructuras guardadas **aparte de los mundos**, en `/data/structures`: siguen ahí aunque se borre el mundo del que
salieron y se pueden llevar a cualquier mundo.

- **Añadir**: en Mundos → Estructuras, **A la biblioteca** en la estructura; o subir un `.mcstructure` aquí.
- **Llevar a un mundo…**: elige el mundo y el nombre. Queda como `cubekeeper:nombre` (con copia del mundo antes) y se
  coloca desde Mundos con **Colocar…**. Si es el mundo en marcha, hay que reiniciar el servidor.
- **Descargar** y **Borrar** (los mundos a los que ya se llevó la conservan).

Cada una se ve con su vista previa grande. `/data/structures` no entra en las copias de los mundos: inclúyelo en las
instantáneas del dataset del NAS.

## Realms

Para traer un mundo de un Realm:

1. **Conectar cuenta**: aparece un código. Ábrelo en `microsoft.com/link` e inicia sesión con la cuenta dueña del Realm.
   CubeKeeper nunca ve la contraseña.
2. Elige el Realm y la ranura (salen siempre las tres) → **Importar…** → **Descargar e importar**.

La sesión se guarda cifrada y se renueva sola cada día; si deja de funcionar, llega un aviso. **Desconectar** la borra.

Usa la API de Realms del propio juego, que no es pública: si Mojang la cambia, puede dejar de funcionar hasta que se
actualice CubeKeeper.

## Complementos

Instalar `.mcpack` y `.mcaddon` (comportamiento y recursos), activarlos y desactivarlos. Hace falta reiniciar el
servidor para que se apliquen. Funcionan también en Xbox, móvil y tableta: al entrar, el juego pregunta si descarga
los paquetes del servidor (hay que decir que sí). Los del Marketplace no se pueden copiar y los mods de Java no sirven.

Dónde encontrarlos gratis: **CurseForge** (sección Minecraft Bedrock; la más segura), **MCPEDL** (mucha publicidad y
botones de descarga falsos) y **Planet Minecraft**. Baja solo `.mcpack`, `.mcaddon` o `.mcstructure`, nunca `.exe` ni
`.apk`, y mira que sean para una versión reciente. Si piden «experimentos», puede que no funcionen en el servidor.

## Ajustes

Editor de `server.properties` con explicación de cada opción y validación. Guarda una copia del archivo antes de cada
cambio. Si algún ajuste se aparta de la configuración probada (puertos, NetherNet, visibilidad en LAN…), el panel lo
avisa y deja aplicar la recomendada con un botón.

## Copias

Copias del mundo sin parar la partida: cada hora si alguien ha jugado (24 horarias, 14 diarias y 8 semanales), antes de
cada cambio importante y a mano con **Hacer copia ahora**. Se guardan en `/data/backups` y en el segundo destino.
**Restaurar…** vuelve a una copia (haciendo antes otra de seguridad). **Descargar** baja el `.mcworld`.

- **Comprobación:** cada semana se abre una copia al azar para ver que se podría restaurar (que tiene el mundo completo
  y ningún archivo dañado). Si alguna está mal, llega un aviso. **Comprobar una ahora** lo hace en el momento.
- **Espacio en disco:** cuánto queda libre en `/data` y en el segundo destino, y cuánto ocupa cada cosa (copias,
  mundos, versiones, mapa…). Si queda menos del 10 % o de 5 GB, llega un aviso al móvil y sale en el Panel
  (configurable con `CUBEKEEPER_DISK_WARN_PERCENT` y `CUBEKEEPER_DISK_WARN_GB`).

## Mapa

Mapa del mundo con uNmINeD o bedrock-viz, que se instalan desde la propia página (desde su web oficial). Se genera
cada noche y con **Generar ahora**. Los operadores lo ven, pero no lo configuran.

## Comprobar funciones

Solo administradores, en el **mundo de pruebas**, con el servidor en marcha y alguien dentro. **Comprobar** prueba con
el juego de verdad lo que no se puede probar fuera: leer dónde está el jugador, dar órdenes desde la consola, guardar
una estructura y cargarla con cada giro y espejo, colocar delante y deshacer, y llevar al jugador. Construye unos
bloques junto a él (encima de su cabeza) y los borra al terminar. Cada paso sale con **OK**, **Aviso** o **Falla**; si
algo falla, el texto de abajo es lo que hay que pasar al pedir ayuda (incluye lo que respondió el servidor y, si un
giro no cuadra, cuál aplica el juego en realidad).

El panel recuerda la última comprobación y con qué versión de BDS se hizo. Si BDS cambia de versión (una actualización
automática, por ejemplo), el **Panel** lo dice y llega un aviso al móvil (tipo «Actualizaciones»), una vez por versión,
para volver a comprobar: una versión nueva puede cambiar cómo responde el juego. El Panel también lo recuerda si no se ha
comprobado nunca o si la última tuvo fallos.

## Consola

La salida del servidor en vivo y una barra para enviar comandos de BDS (`list`, `say`, `kick`…).

**Descargar diagnóstico** baja un `.zip` con el estado, las versiones, la configuración (sin contraseñas, tokens ni
secretos), el espacio en disco, la lista de copias, el registro reciente de CubeKeeper, la consola reciente,
`server.properties` y el último registro del mapa. Es lo que hay que pasar cuando algo falla, en lugar de buscar
registros en la shell.

## Avisos al móvil

Con la app **ntfy**:

1. **Avisos** → «Generar» un tema difícil de adivinar, escribe la dirección del panel y **Guardar**.
2. En la app ntfy, suscríbete a ese tema.
3. (Opcional) Escribe la versión de **MCXboxBroadcast** (un número, por ejemplo 166) y, si lo tienes de respaldo, la
   de **BedrockConnect**: te avisará cuando salga otra, junto con las versiones nuevas de BDS. MCXboxBroadcast no deja
   ver qué versión corre: al actualizarlo, pulsa **Comprobar ahora** y **Ya la he actualizado**.
4. Elige qué avisos quieres: solicitudes de acceso, caídas, copias fallidas, actualizaciones, versiones nuevas de BDS,
   fallos de mantenimiento (mapa nocturno, segundo destino de copias, cuenta de Realms) y entradas y salidas.

## Auditoría

Quién hizo qué y cuándo: inicios de sesión (con IP), cambios de ajustes, accesos, mundos, copias, expulsiones por las
normas de familia, etc.

## Usuarios y Mi cuenta

**Usuarios** (administradores): crear usuarios, cambiar su rol o contraseña, desbloquearlos y quitarles la verificación
en dos pasos.

**Mi cuenta** (clic en tu nombre): cambiar tu contraseña, activar la verificación en dos pasos con una app de
autenticación (Google o Microsoft Authenticator; guarda los códigos de recuperación) y **Cerrar las demás sesiones**
si entraste desde un equipo que no es tuyo o perdiste el móvil. Un administrador puede hacer lo mismo con otro usuario
desde Usuarios → **Cerrar sesiones**. Dejan de valer en menos de un minuto.
