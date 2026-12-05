# Jugar con amigos de fuera de casa

Cómo dejar que amigos que no están en casa ni tienen la VPN entren al servidor, también desde la Xbox (que no puede
usar WireGuard). Solo se abre **el servidor del juego**: el panel sigue sin salir a Internet (Access List de NPM más su
propio login), como siempre.

> Para ti y la familia, fuera de casa lo mejor sigue siendo la VPN de WireGuard en el PC, el ROG Ally o el móvil: no
> hace falta abrir nada. Esta guía es para amigos.

## Antes de abrir nada

1. **Acceso → Solo aprobados.** Con el servidor visible desde Internet, que no entre cualquiera que lo encuentre.
2. **Ajustes → Permiso por defecto: Miembro** (`default-player-permission-level=member`). Nadie es operador salvo que
   lo cambies tú en Acceso.
3. **`online-mode=true`** (ya viene así): cada jugador entra con su cuenta de Microsoft, nadie puede hacerse pasar por
   otro.
4. Comprueba que las **copias** nocturnas funcionan (Copias) y que **Avisos** tiene ntfy configurado: llegará un aviso
   con cada solicitud de acceso.
5. Ten el servidor **actualizado** (el Panel avisa de las versiones nuevas de BDS).

## 1. El nombre: `mc.alucard86.fyi`

- En Cloudflare, un registro **CNAME** `mc` → `casa.alucard86.fyi` (el que ya actualiza tu contenedor de IP dinámica),
  en modo **solo DNS** (nube **gris**). El proxy de Cloudflare (nube naranja) solo vale para webs: con él el juego no
  conecta.
- En AdGuard, una **reescritura DNS** `mc.alucard86.fyi` → `192.168.1.21`, para que en casa se vaya directo al NAS y no
  dé la vuelta por el router (muchos routers no lo permiten).

NPM no interviene: el juego no es una web.

## 2. El router: dos puertos hacia el NAS

Redirige (port forwarding) hacia `192.168.1.21`:

| Puerto | Protocolo | Para qué |
|---|---|---|
| 19132 | TCP | Negociación de la conexión (NetherNet, `server-port`) |
| 19140 | UDP | La partida (`server-udp-ports`) |

**Nada más.** Ni el 7551 (descubrimiento en la red de casa), ni el puerto del panel, ni el 443 para esto.

Si los amigos solo van a entrar desde la **Xbox por Amigos**, puede que baste con el **UDP 19140** (la negociación la
hace MCXboxBroadcast desde casa). Prueba primero solo con ese y añade el TCP 19132 si hace falta o para PC y móvil.

## 3. Cómo entran

- **Xbox (y PlayStation o Switch):** agregan como amigo la cuenta secundaria de MCXboxBroadcast (ver
  [XBOX.md](XBOX.md#opción-1-amigos-con-mcxboxbroadcast-recomendada)) y entran desde **Jugar → Amigos**. No necesitan
  escribir ninguna dirección.
- **PC, móvil o tablet:** **Jugar → Servidores → Añadir servidor**, dirección `mc.alucard86.fyi`, puerto `19132`.

La primera vez:

1. En el panel, **Acceso → Activar inscripción** (5–15 minutos).
2. El amigo intenta entrar: le sale «Solicitud enviada» y a ti te llega el aviso al móvil.
3. Apruébalo en **Acceso** como **Miembro** (o **Visitante** si solo va a mirar). Si quieres, ponle normas en
   **Familia**.

A partir de ahí entra directamente cuando quiera, aunque cambie de gamertag (se le reconoce por su XUID).

## 4. Comprobarlo

Desde el móvil **con los datos móviles** (wifi apagada), añade `mc.alucard86.fyi:19132` en el juego y entra. Si
funciona así, funcionará para los amigos.

## Si no funciona

- **No conecta desde fuera, pero en casa sí:**
  - revisa las dos redirecciones del router (protocolo correcto: TCP para el 19132 y UDP para el 19140);
  - comprueba que `mc.alucard86.fyi` resuelve a tu IP pública (`nslookup mc.alucard86.fyi 1.1.1.1`) y que la nube de
    Cloudflare está gris.
- **CGNAT:** si la IP «WAN» que muestra el router no es la misma que ves en una web como «cuál es mi IP», tu operador
  te tiene detrás de CGNAT y no se pueden abrir puertos. Pide al operador una **IP pública** (suele ser gratis) o
  desactivar el CGNAT.
- **Desde casa no conecta con `mc.alucard86.fyi`:** falta la reescritura de AdGuard (o el dispositivo no usa AdGuard
  como DNS). Mientras, en casa usa `192.168.1.21`.
- **Le expulsa con «Solicitud enviada» después de aprobarlo:** comprueba en Acceso que está en la lista y no en
  Bloqueados.
- **Xbox: aparece en Amigos pero se queda cargando:** falta el UDP 19140 en el router, o la red del amigo es muy
  restrictiva (algunas redes de empresa o de hotel). Prueba desde otra red.

## Si quieres cerrarlo

Quita las dos redirecciones del router. El servidor sigue funcionando en casa y por la VPN igual que antes. Puedes
dejar el CNAME `mc` puesto: sin puertos abiertos no lleva a ningún sitio.
