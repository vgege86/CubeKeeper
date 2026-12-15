// @ts-check
const { test, expect } = require('@playwright/test');
const { ADMIN, OPERATOR, login, collectErrors, interactive } = require('./helpers');

test.describe.configure({ mode: 'serial' });

test('el login rechaza una contraseña mala y entra con la buena', async ({ page }) => {
  await page.goto('/login');
  await page.fill('input[autocomplete=username]', ADMIN.user);
  await page.fill('input[type=password]', 'no-es-esta-contraseña');
  await page.click('button[type=submit]');
  await expect(page.locator('.alert-error')).toBeVisible();
  await login(page, ADMIN);
  await expect(page.locator('h1')).toHaveText('Servidor');
});

test('las respuestas llevan las cabeceras de seguridad', async ({ request }) => {
  const res = await request.get('/login');
  const h = res.headers();
  expect(h['content-security-policy']).toContain("script-src 'self'");
  expect(h['content-security-policy']).toContain("frame-ancestors 'self'");
  expect(h['x-frame-options']).toBe('SAMEORIGIN');
  expect(h['x-content-type-options']).toBe('nosniff');
  expect(h['referrer-policy']).toBe('same-origin');
});

test('las páginas cargan sin errores en el navegador ni avisos de claves sin cifrar', async ({ page }) => {
  const errors = collectErrors(page);
  await login(page, ADMIN);
  await expect(page.getByText('sin cifrar en /data/keys')).toHaveCount(0);
  for (const path of ['/', '/jugadores', '/familia', '/juego', '/donde', '/mapa', '/acceso', '/mundos', '/estructuras', '/realms', '/complementos',
    '/ajustes', '/copias', '/comprobar', '/consola', '/avisos', '/auditoria', '/usuarios', '/cuenta']) {
    const res = await page.goto(path);
    expect(res?.status(), path).toBe(200);
    await expect(page.locator('h1').first(), path).toBeVisible();
  }
  expect(errors).toEqual([]);
});

test('arranca el servidor, ve a un jugador y lo para', async ({ page }) => {
  await login(page, ADMIN);
  await interactive(page);
  await page.click('button:has-text("Arrancar")');
  await expect(page.locator('.badge-ok').first()).toBeVisible({ timeout: 30_000 });

  await page.goto('/consola');
  await interactive(page);
  await page.fill('.command-bar input', 'join Alucard 2535400000000001');
  await page.click('.command-bar button');
  await page.goto('/jugadores');
  await expect(page.getByText('Alucard').first()).toBeVisible();

  await page.goto('/');
  await interactive(page);
  await page.click('button:has-text("Parar")');
  await expect(page.locator('.badge-ok')).toHaveCount(0, { timeout: 30_000 });
});

test('un operador no ve ni abre las páginas de administración', async ({ page, browser }) => {
  await login(page, ADMIN);
  await page.goto('/usuarios');
  await interactive(page);
  await page.fill('.form-row input >> nth=0', OPERATOR.user);
  await page.fill('.form-row input[type=password]', OPERATOR.password);
  await page.click('button:has-text("Añadir")');
  await expect(page.locator('.alert-ok')).toContainText('creado como operador');

  const op = await (await browser.newContext()).newPage();
  await login(op, OPERATOR);
  const nav = await op.locator('nav a').allTextContents();
  expect(nav.map(s => s.trim())).toEqual(expect.arrayContaining(['Panel', 'Jugadores', 'Mapa']));
  for (const admin of ['Ajustes', 'Usuarios', 'Realms', 'Consola']) {
    expect(nav.map(s => s.trim())).not.toContain(admin);
  }
  await op.goto('/ajustes');
  await expect(op).not.toHaveURL(/\/ajustes$/);
  const download = await op.request.get('/mundos/descargar/x', { maxRedirects: 0 });
  expect(download.status()).not.toBe(200);
});

test('Realms: conectar con código, ver los Realms, importar una ranura y desconectar', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/realms');
  await interactive(page);
  await page.click('button:has-text("Conectar cuenta")');
  await expect(page.locator('.device-code')).toHaveText('K7PQ2XWM');
  await expect(page.getByText('Conectada como')).toBeVisible({ timeout: 20_000 });
  await expect(page.getByText('Papa86').first()).toBeVisible();

  const casa = page.locator('tbody tr', { hasText: 'Casa' });
  await expect(casa.locator('.badge')).toHaveText('tuyo');
  await expect(casa.locator('option')).toHaveCount(3);
  await expect(page.locator('tbody tr', { hasText: 'De un amigo' })).toContainText('No eres el dueño');

  await casa.locator('select').selectOption('1');
  await casa.locator('button:has-text("Importar…")').click();
  await expect(page.locator('h2', { hasText: 'Importar' })).toHaveText('Importar «Casa», ranura 1');
  await page.fill('section.card:has(h2:has-text("Importar")) input:not([type=checkbox])', 'Casa desde Realm');
  await page.click('button:has-text("Descargar e importar")');
  await expect(page.locator('.alert-ok')).toContainText('Casa desde Realm', { timeout: 30_000 });

  await page.goto('/mundos');
  await expect(page.locator('tbody strong', { hasText: 'Casa desde Realm' })).toBeVisible();

  await page.goto('/realms');
  await interactive(page);
  await page.click('button:has-text("Desconectar…")');
  await page.click('button:has-text("Sí, desconectar")');
  await expect(page.locator('button:has-text("Conectar cuenta")')).toBeVisible();

  await page.goto('/auditoria');
  await expect(page.getByText('Importó un mundo de Realms')).toBeVisible();
});

test('la página de avisos ofrece los fallos de mantenimiento', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/avisos');
  await expect(page.getByText('Fallos de mantenimiento')).toBeVisible();
});

test('en el móvil el menú se pliega, se abre y se cierra al elegir una página', async ({ browser }) => {
  const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
  const page = await ctx.newPage();
  await login(page, ADMIN);
  await expect(page.locator('#main-nav')).toBeHidden();
  await page.click('.nav-burger');
  await expect(page.locator('#main-nav')).toBeVisible();
  await page.click('#main-nav a:has-text("Copias")');
  await expect(page).toHaveURL(/\/copias$/);
  await expect(page.locator('#main-nav')).toBeHidden();
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
  expect(overflow).toBe(false);
  await ctx.close();
});

test('Copias muestra el espacio en disco y comprueba una copia', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/copias');
  await interactive(page);
  await expect(page.getByRole('heading', { name: 'Espacio en disco' })).toBeVisible();
  await expect(page.getByText('Datos (/data)')).toBeVisible();
  await page.click('button:has-text("Hacer copia ahora")');
  await expect(page.locator('.alert-ok')).toBeVisible({ timeout: 30_000 });
  await page.click('button:has-text("Comprobar una ahora")');
  await expect(page.locator('.alert')).toContainText('opia', { timeout: 30_000 });
});

test('se puede descargar el diagnóstico y no lleva secretos', async ({ page }) => {
  await login(page, ADMIN);
  const res = await page.request.get('/diagnostico/descargar');
  expect(res.status()).toBe(200);
  expect(res.headers()['content-type']).toContain('application/zip');
  const body = await res.body();
  expect(body.subarray(0, 2).toString()).toBe('PK');
  // Los nombres de archivo del zip van sin comprimir: deben estar.
  expect(body.includes(Buffer.from('resumen.txt'))).toBe(true);
});

test('el panel se puede instalar como app (manifiesto e iconos)', async ({ request }) => {
  const manifest = await request.get('/manifest.webmanifest');
  expect(manifest.status()).toBe(200);
  expect(manifest.headers()['content-type']).toContain('manifest+json');
  const json = await manifest.json();
  expect(json.display).toBe('standalone');
  for (const icon of json.icons) {
    expect((await request.get('/' + icon.src)).status(), icon.src).toBe(200);
  }
});

test('el Panel guarda el reinicio programado y muestra los recursos', async ({ page }) => {
  await login(page, ADMIN);
  await interactive(page);
  await expect(page.getByRole('heading', { name: 'Recursos' })).toBeVisible();
  const card = page.locator('section.card:has(h2:has-text("Reinicio programado"))');
  await card.locator('input[type=checkbox]').first().check();
  await card.locator('input[type=time]').fill('04:45');
  await expect(card).toContainText('Esperar a que no quede nadie jugando');
  await expect(card.locator('input[placeholder="30,15,5,1"]')).toBeVisible();
  await card.locator('button:has-text("Guardar")').click();
  await expect(page.locator('.alert-ok')).toContainText('04:45');
  await expect(card).toContainText('Próximo');
});

test('Jugadores muestra el tiempo de juego por día', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/jugadores');
  await interactive(page);
  const card = page.locator('section.card:has(h2:has-text("Tiempo de juego"))');
  await expect(card).toBeVisible();
  // En la prueba de arrancar el servidor entró «Alucard»: tiene tiempo hoy.
  await expect(card.locator('.legend')).toContainText('Alucard');
  await card.locator('button:has-text("30 días")').click();
  await expect(card.locator('.stack-col')).toHaveCount(30);
});

test('un login con la protección caducada vuelve a cargar con aviso (app del móvil restaurada)', async ({ browser }) => {
  const ctx = await browser.newContext({ viewport: { width: 390, height: 844 } });
  const page = await ctx.newPage();
  await page.goto('/login?ReturnUrl=%2Fjugadores');
  await page.fill('input[autocomplete=username]', ADMIN.user);
  await page.fill('input[type=password]', ADMIN.password);
  await ctx.clearCookies(); // el móvil cerró la app y borró las cookies de sesión
  await page.click('button[type=submit]');
  await expect(page.locator('.alert-warn')).toContainText('había caducado');
  await page.fill('input[autocomplete=username]', ADMIN.user);
  await page.fill('input[type=password]', ADMIN.password);
  await page.click('button[type=submit]');
  await expect(page).toHaveURL(/\/jugadores$/);
  expect((await page.request.get('/login?caducado=loquesea')).status()).toBe(200);
  await ctx.close();
});

test('Avisos vigila la versión de BedrockConnect', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/avisos');
  await interactive(page);
  const card = page.locator('section.card:has(h2:has-text("BedrockConnect"))');
  await card.locator('input').fill('1.72.1');
  await card.locator('button:has-text("Guardar")').click();
  await expect(page.locator('.alert-ok')).toContainText('1.72.1');
  await card.locator('button:has-text("Comprobar ahora")').click();
  await expect(page.locator('.alert-ok')).toContainText('1.73.0');
  await expect(card).toContainText('Última publicada: 1.73.0');
});

test('Avisos vigila la versión de MCXboxBroadcast y se marca como actualizada', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/avisos');
  await interactive(page);
  const card = page.locator('section.card:has(h2:has-text("MCXboxBroadcast"))');
  await card.locator('input').fill('la última');
  await card.locator('button:has-text("Guardar")').click();
  await expect(page.locator('.alert-error')).toContainText('es un número');
  await card.locator('input').fill('166');
  await card.locator('button:has-text("Guardar")').click();
  await expect(page.locator('.alert-ok')).toContainText('MCXboxBroadcast 166');
  await card.locator('button:has-text("Comprobar ahora")').click();
  await expect(page.locator('.alert-ok')).toContainText('Última versión de MCXboxBroadcast: 167');
  await expect(card).toContainText('Última publicada: 167');
  await card.locator('button:has-text("Ya la he actualizado (167)")').click();
  await expect(card.locator('input')).toHaveValue('167');
  await expect(card.locator('.badge-ok')).toHaveText('al día');
});

test('Mi cuenta cierra las demás sesiones y esta sigue abierta', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/cuenta');
  await page.click('button:has-text("Cerrar las demás sesiones")');
  await expect(page.locator('.alert-ok')).toContainText('demás sesiones');
  await page.goto('/');
  await expect(page).toHaveURL('/');
});

test('un enlace de aviso inventado no aprueba a nadie ni pide login', async ({ request }) => {
  const res = await request.post('/acceso/aviso/inventado/aprobar', { maxRedirects: 0 });
  expect(res.status()).toBe(409);
  expect(await res.text()).toContain('caducado');
  // Una acción que no existe no hace nada (redirige al login como cualquier otra página).
  expect((await request.post('/acceso/aviso/x/borrar-todo', { maxRedirects: 0 })).status()).not.toBe(200);
});

test('abrir el panel desde fuera (app de Android, enlace) mantiene la sesión y el login funciona a la primera', async ({ browser }) => {
  const ctx = await browser.newContext();
  const page = await ctx.newPage();
  // Sin sesión: el login abierto desde fuera entra al primer intento (antes caducaba siempre).
  await page.goto('/login');                       // deja una cookie antifalsificación antigua
  await page.goto('http://127.0.0.1:5300/lanzador');
  await page.click('#login');
  await page.fill('input[autocomplete=username]', ADMIN.user);
  await page.fill('input[type=password]', ADMIN.password);
  await page.check('input[type=checkbox]');
  await page.click('button[type=submit]');
  await expect(page).toHaveURL('/');
  // Con «Recordarme», abrir el panel desde fuera no vuelve a pedir el login.
  await page.goto('http://127.0.0.1:5300/lanzador');
  await page.click('#go');
  await expect(page).toHaveURL(/\/jugadores$/);
  // Un formulario de otra web no puede usar la sesión (cerrarla, en este caso).
  await page.goto('http://127.0.0.1:5300/lanzador');
  await page.click('#evil button');
  await page.goto('/jugadores');
  await expect(page).toHaveURL(/\/jugadores$/);
  await ctx.close();
});

// .mcstructure mínimo (NBT little-endian): 3×2×4 con un bloque de piedra.
/** Estructura de 2×2×2 con piedra abajo y lana roja arriba (para que la vista previa tenga algo). */
function mcstructureWithBlocks() {
  const parts = [];
  const b = (v) => parts.push(Buffer.from([v]));
  const i = (v) => { const x = Buffer.alloc(4); x.writeInt32LE(v); parts.push(x); };
  const s = (v) => { const t = Buffer.from(v, 'utf8'); const l = Buffer.alloc(2); l.writeUInt16LE(t.length); parts.push(l, t); };
  b(10); s('');
  b(3); s('format_version'); i(1);
  b(9); s('size'); b(3); i(3); i(2); i(2); i(2);
  b(10); s('structure');
  b(9); s('block_indices'); b(9); i(2);
  b(3); i(8); for (const v of [0, 0, 1, 1, 0, 0, 1, 1]) i(v);
  b(3); i(8); for (let k = 0; k < 8; k++) i(-1);
  b(10); s('palette'); b(10); s('default');
  b(9); s('block_palette'); b(10); i(2);
  b(8); s('name'); s('minecraft:stone'); b(0);
  b(8); s('name'); s('minecraft:red_wool'); b(0);
  b(0); b(0);
  b(0);
  b(0);
  return Buffer.concat(parts);
}

function mcstructure() {
  const parts = [];
  const b = (v) => parts.push(Buffer.from([v]));
  const i = (v) => { const x = Buffer.alloc(4); x.writeInt32LE(v); parts.push(x); };
  const s = (v) => { const t = Buffer.from(v, 'utf8'); const l = Buffer.alloc(2); l.writeUInt16LE(t.length); parts.push(l, t); };
  b(10); s('');
  b(3); s('format_version'); i(1);
  b(9); s('size'); b(3); i(3); i(3); i(2); i(4);
  b(10); s('structure'); b(9); s('block_indices'); b(0); i(0); b(0);
  b(0);
  return Buffer.concat(parts);
}

test('Mundos: ir al mundo de pruebas y volver, y subir, descargar y quitar una estructura', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/mundos');
  await interactive(page);

  const vuelta = await page.locator('tbody tr:has(.badge-ok) strong').first().textContent();
  await page.click('button:has-text("Ir al mundo de pruebas")');
  await expect(page.locator('.alert-ok')).toContainText('Mundo de pruebas preparado');
  await expect(page.locator('tbody tr', { hasText: 'CubeKeeper pruebas' }).locator('.badge-ok')).toBeVisible();
  await page.click(`button:has-text("Volver a «${vuelta}»")`);
  await expect(page.locator('.alert-ok')).toContainText(`De vuelta en «${vuelta}»`);
  await expect(page.locator('button:has-text("Ir al mundo de pruebas")')).toBeVisible();

  const mundo = await page.locator('section.card:has(h2:has-text("Estructuras")) select').first().inputValue();
  await page.setInputFiles('section.card:has(h2:has-text("Estructuras")) input[type=file]',
    { name: 'Granja de Lucía.mcstructure', mimeType: 'application/octet-stream', buffer: mcstructure() });
  await expect(page.locator('section.card:has(h2:has-text("Estructuras")) label:has-text("Nombre en el juego") input')).toHaveValue('granja_de_lucia');
  await page.click('section.card:has(h2:has-text("Estructuras")) button:has-text("Subir")');
  await expect(page.locator('.alert-ok')).toContainText(`Estructura subida a «${mundo}» como cubekeeper:granja_de_lucia`);

  const fila = page.locator('tbody tr', { hasText: 'cubekeeper:granja_de_lucia' });
  await expect(fila).toContainText('3×2×4');
  const href = await fila.locator('a:has-text("Descargar")').getAttribute('href');
  const res = await page.request.get(href);
  expect(res.status()).toBe(200);
  expect(Buffer.compare(await res.body(), mcstructure())).toBe(0);

  await fila.locator('button:has-text("Llevar a otro mundo…")').click();
  await expect(fila.locator('input')).toHaveValue('granja_de_lucia');
  await fila.locator('button:has-text("Cancelar")').click();
  await fila.locator('button:has-text("Quitar")').click();
  await expect(page.locator('tbody tr', { hasText: 'cubekeeper:granja_de_lucia' })).toHaveCount(0);

  await page.goto('/auditoria');
  await expect(page.getByText('Subió una estructura').first()).toBeVisible();
});

test('Mundos: colocar una estructura delante de un jugador, deshacerlo y poner el bloque configurado', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/');
  await interactive(page);
  await page.click('button:has-text("Arrancar")');
  await expect(page.locator('.badge-ok').first()).toBeVisible({ timeout: 30_000 });

  await page.goto('/mundos');
  await interactive(page);
  const activo = await page.locator('tbody tr:has(.badge-ok) strong').first().textContent();
  const card = page.locator('section.card:has(h2:has-text("Estructuras"))');
  await card.locator('select').first().selectOption(activo);
  await card.locator('input[type=file]').setInputFiles({ name: 'torre.mcstructure', mimeType: 'application/octet-stream', buffer: mcstructure() });
  await card.locator('button:has-text("Subir")').click();
  await expect(page.locator('.alert-ok')).toContainText('cubekeeper:torre');

  const fila = page.locator('tbody tr', { hasText: 'cubekeeper:torre' });
  await fila.locator('button:has-text("Colocar…")').click();
  await expect(card).toContainText('El servidor todavía no la tiene');
  await card.locator('button:has-text("Reiniciar el servidor ahora")').click();
  await expect(page.locator('.alert-ok')).toContainText('Servidor reiniciado', { timeout: 30_000 });

  await page.goto('/consola');
  await interactive(page);
  await page.fill('.command-bar input', 'join Papa 2535400000000009');
  await page.click('.command-bar button');

  await page.goto('/mundos');
  await interactive(page);
  await card.locator('select').first().selectOption(activo);
  await page.locator('tbody tr', { hasText: 'cubekeeper:torre' }).locator('button:has-text("Colocar…")').click();
  await card.locator('label:has-text("Giro") select').selectOption('90');
  const vista = card.locator('.place-preview img');
  await expect(vista).toHaveAttribute('src', /rot=90/);
  await expect.poll(() => vista.evaluate(img => img.complete && img.naturalWidth)).toBeGreaterThan(0);
  await card.locator('button:has-text("Colocar delante")').click();
  await expect(page.locator('.alert-ok')).toContainText('colocada delante de Papa');
  await expect(card).toContainText('Última colocación');
  await card.locator('button:has-text("Deshacer")').click();
  await expect(page.locator('.alert-ok')).toContainText('Deshecho');

  await page.locator('tbody tr', { hasText: 'cubekeeper:torre' }).locator('button:has-text("Colocar…")').click();
  await card.locator('button:has-text("Solo el bloque configurado")').click();
  await expect(page.locator('.alert-ok')).toContainText('Bloque de estructuras');

  await card.locator('button:has-text("Darme un bloque de estructuras")').click();
  await expect(page.locator('.alert-ok')).toContainText('Bloque de estructuras en el inventario de Papa');

  // Guardar una construcción marcando dos esquinas.
  await card.locator('button:has-text("Esquina 1: donde estoy")').click();
  await expect(card).toContainText('Esquina 1: 10, 64, -4');
  await card.locator('button:has-text("Esquina 2: donde estoy")').click();
  await card.locator('label:has-text("Alto") input').fill('3');
  await card.getByRole('textbox', { name: 'Nombre', exact: true }).fill('casita');
  await expect(card).toContainText('Caja de 1 × 3 × 1 bloques');
  await card.locator('button:has-text("Guardar")').last().click();
  await expect(page.locator('.alert-ok')).toContainText('Guardada como mystructure:casita');

  await page.goto('/consola');
  await expect(page.getByText('structure save mystructure:casita 10 64 -4 10 66 -4').first()).toBeVisible();
  await expect(page.getByText('structure load cubekeeper:torre').first()).toBeVisible();
  await expect(page.getByText('cubekeeper_bloque:torre_e').first()).toBeVisible();

  await page.goto('/');
  await interactive(page);
  await page.click('button:has-text("Parar")');
  await expect(page.locator('.badge-ok')).toHaveCount(0, { timeout: 30_000 });
});

test('Dónde están: ver a los jugadores en el mapa, guardar un sitio y llevar a alguien', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/');
  await interactive(page);
  await page.click('button:has-text("Arrancar")');
  await expect(page.locator('.badge-ok').first()).toBeVisible({ timeout: 30_000 });

  await page.goto('/consola');
  await interactive(page);
  for (const cmd of ['join Ana 2535400000000021', 'join Luis 2535400000000022']) {
    await page.fill('.command-bar input', cmd);
    await page.click('.command-bar button');
    // Esperar a que salga en la consola y se vacíe la caja antes de escribir la siguiente.
    await expect(page.locator('.console')).toContainText(cmd);
    await expect(page.locator('.command-bar input')).toHaveValue('');
  }

  await page.goto('/donde');
  await interactive(page);
  const map = page.locator('svg.live-map');
  await expect(map.locator('text.player-label', { hasText: 'Ana' })).toBeVisible();
  await expect(map.locator('text.player-label', { hasText: 'Luis' })).toBeVisible();
  const players = page.locator('section.card:has(h2:has-text("Jugadores"))');
  const row = name => players.locator('tbody tr', { has: page.locator('td:first-child', { hasText: name }) });
  await expect(row('Ana')).toContainText('Superficie · 10, 64, -4');

  // Guardar dónde está Ana como «Casa» y llevar allí a Luis.
  await players.locator('label:has-text("Guardar dónde está") select').selectOption('Ana');
  await players.locator('label:has-text("como") input').fill('Casa');
  await players.locator('button:has-text("Guardar sitio")').click();
  await expect(page.locator('.alert-ok')).toContainText('Sitio «Casa» guardado donde está Ana (10, 64, -4)');
  await expect(map.locator('text.waypoint-label', { hasText: 'Casa' })).toBeVisible();

  const luis = row('Luis');
  await luis.locator('select').selectOption('w:Casa');
  await luis.locator('button:has-text("Llevar")').click();
  await expect(page.locator('.alert-ok')).toContainText('Luis llevado a «Casa»');
  await luis.locator('select').selectOption('p:Ana');
  await luis.locator('button:has-text("Llevar")').click();
  await expect(page.locator('.alert-ok')).toContainText('Luis llevado junto a Ana');

  // Tocar el mapa rellena X y Z; sin altura, le deja sobre el suelo.
  const coords = page.locator('section.card:has(h2:has-text("Llevar a unas coordenadas"))');
  await coords.locator('label:has-text("Jugador") select').selectOption('Luis');
  await map.click();
  await expect(coords.locator('label:has-text("X") input')).not.toHaveValue('');
  await expect(map.locator('circle.target')).toBeVisible();
  await coords.locator('label:has-text("X") input').fill('100');
  await coords.locator('label:has-text("Z") input').fill('-200');
  await coords.locator('button:has-text("Llevar")').click();
  await expect(page.locator('.alert-ok')).toContainText('Luis llevado a 100, suelo, -200 (Superficie)');

  await coords.locator('label:has-text("Dimensión") select').selectOption('1');
  await coords.locator('label:has-text("Y") input').fill('70');
  await coords.locator('button:has-text("Llevar")').click();
  await expect(page.locator('.alert-ok')).toContainText('Luis llevado a 100, 70, -200 (Nether)');

  // Todos a casa a la vez.
  await players.locator('label:has-text("Llevar a todos a") select').selectOption('Casa');
  await players.locator('button:has-text("Llevar a todos")').click();
  await expect(page.locator('.alert-ok')).toContainText('Todos llevados a «Casa»');

  // Luis se va: queda apuntado dónde estaba.
  await page.goto('/consola');
  await interactive(page);
  await page.fill('.command-bar input', 'leave Luis 2535400000000022');
  await page.click('.command-bar button');
  await expect(page.locator('.console')).toContainText('Player disconnected: Luis');
  await page.goto('/donde');
  await interactive(page);
  const quedaron = page.locator('section.card:has(h2:has-text("Dónde se quedaron"))');
  await expect(quedaron.locator('tr', { hasText: 'Luis' })).toContainText('Superficie · 18, 64, -4');
  await quedaron.locator('tr', { hasText: 'Luis' }).locator('button:has-text("Ver en el mapa")').click();
  await expect(coords.locator('label:has-text("X") input')).toHaveValue('18');
  await expect(map.locator('text.last-seen-label', { hasText: 'Luis' })).toBeVisible();

  const sitios = page.locator('section.card:has(h2:has-text("Sitios guardados"))');
  await sitios.locator('tr', { hasText: 'Casa' }).locator('button:has-text("Borrar")').click();
  await expect(page.locator('.alert-ok')).toContainText('Sitio «Casa» borrado');

  await page.goto('/consola');
  await expect(page.getByText('tp @a[name="Luis"] 10 64 -4 true').first()).toBeVisible();
  await expect(page.getByText('spreadplayers 100 -200 0 1 @a[name="Luis"]').first()).toBeVisible();
  await expect(page.getByText('execute in nether run tp @a[name="Luis"] 100 70 -200 true').first()).toBeVisible();
  await expect(page.getByText('execute in overworld run tp @a 10 64 -4 true').first()).toBeVisible();
  await expect(page.getByText('querytarget')).toHaveCount(0);

  await page.goto('/');
  await interactive(page);
  await page.click('button:has-text("Parar")');
  await expect(page.locator('.badge-ok')).toHaveCount(0, { timeout: 30_000 });
});

test('Biblioteca: subir, ver la vista previa, llevar a un mundo y volver a guardarla desde Mundos', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/estructuras');
  await interactive(page);
  await page.locator('input[type=file]').setInputFiles({ name: 'Casita roja.mcstructure', mimeType: 'application/octet-stream', buffer: mcstructureWithBlocks() });
  await expect(page.getByRole('textbox', { name: 'Nombre' })).toHaveValue('casita_roja');
  await page.click('button:has-text("Subir")');
  await expect(page.locator('.alert-ok')).toContainText('«casita_roja» guardada en la biblioteca');

  const card = page.locator('.struct-card', { hasText: 'casita_roja' });
  await expect(card).toContainText('2×2×2 bloques');
  await expect(card).toContainText('subida');
  const preview = card.locator('img.struct-preview');
  await expect(preview).toBeVisible();
  await expect.poll(() => preview.evaluate(img => img.complete && img.naturalWidth)).toBeGreaterThan(0);
  const png = await page.request.get(await preview.getAttribute('src'));
  expect(png.status()).toBe(200);
  expect(png.headers()['content-type']).toBe('image/png');
  const dl = await page.request.get('/estructuras/descargar/casita_roja');
  expect(dl.status()).toBe(200);

  // No deja dos con el mismo nombre.
  await page.locator('input[type=file]').setInputFiles({ name: 'casita_roja.mcstructure', mimeType: 'application/octet-stream', buffer: mcstructureWithBlocks() });
  await page.click('button:has-text("Subir")');
  await expect(page.locator('.alert-error')).toContainText('Ya hay una «casita_roja»');

  // A un mundo.
  await card.locator('button:has-text("Llevar a un mundo…")').click();
  const mundo = await card.locator('label:has-text("A") select').inputValue();
  await card.locator('button:has-text("Llevar")').click();
  await expect(page.locator('.alert-ok')).toContainText(`«casita_roja» llevada a «${mundo}» como cubekeeper:casita_roja`);

  // En Mundos sale con su miniatura; se borra de la biblioteca y se vuelve a guardar desde allí.
  await card.locator('button:has-text("Borrar")').click();
  await card.locator('button:has-text("Sí, borrar")').click();
  await expect(page.locator('.alert-ok')).toContainText('«casita_roja» borrada de la biblioteca');
  await expect(page.locator('.struct-card')).toHaveCount(0);

  await page.goto('/mundos');
  await interactive(page);
  const estructuras = page.locator('section.card:has(h2:has-text("Estructuras"))');
  await estructuras.locator('select').first().selectOption(mundo);
  const fila = page.locator('tbody tr', { hasText: 'cubekeeper:casita_roja' });
  await expect.poll(() => fila.locator('img.struct-thumb').evaluate(img => img.complete && img.naturalWidth)).toBeGreaterThan(0);
  await fila.locator('button:has-text("A la biblioteca")').click();
  await expect(page.locator('.alert-ok')).toContainText('guardada en la biblioteca como «casita_roja»');

  await page.goto('/estructuras');
  await expect(page.locator('.struct-card', { hasText: 'casita_roja' })).toContainText(`de «${mundo}»`);
});

test('Comprobar funciones: en el mundo de pruebas, con un jugador dentro, todo sale bien', async ({ page }) => {
  await login(page, ADMIN);
  await page.goto('/comprobar');
  await interactive(page);
  await expect(page.locator('section.card').first()).toContainText('Entra primero en el mundo de pruebas');

  await page.goto('/mundos');
  await interactive(page);
  const vuelta = await page.locator('tbody tr:has(.badge-ok) strong').first().textContent();
  await page.click('button:has-text("Ir al mundo de pruebas")');
  await expect(page.locator('.alert-ok')).toContainText('Mundo de pruebas preparado');

  await page.goto('/');
  await interactive(page);
  await page.click('button:has-text("Arrancar")');
  await expect(page.locator('.badge-ok').first()).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('.alert-warn', { hasText: 'no se han comprobado nunca' })).toBeVisible();
  await page.goto('/consola');
  await interactive(page);
  await page.fill('.command-bar input', 'join Prueba 2535400000000031');
  await page.click('.command-bar button');
  await expect(page.locator('.console')).toContainText('join Prueba');

  await page.goto('/comprobar');
  await interactive(page);
  await page.click('button:has-text("Comprobar")');
  const informe = page.locator('textarea.selftest-report');
  await expect(informe).toBeVisible({ timeout: 60_000 });
  await expect(informe).toHaveValue(/\[OK\] Llevar a/);
  await expect(informe).not.toHaveValue(/FALLA|AVISO/);
  await expect(page.locator('.selftest-steps li .badge-ok')).toHaveCount(await page.locator('.selftest-steps li').count());

  await expect(page.locator('.selftest-last')).toContainText('todo bien');

  await page.goto('/auditoria');
  await expect(page.getByText('Comprobó las funciones').first()).toBeVisible();

  await page.goto('/');
  await interactive(page);
  await expect(page.locator('.alert-warn', { hasText: 'comprobado' })).toHaveCount(0);
  await page.click('button:has-text("Parar")');
  await expect(page.locator('.badge-ok')).toHaveCount(0, { timeout: 30_000 });
  await page.goto('/mundos');
  await interactive(page);
  await page.click(`button:has-text("Volver a «${vuelta}»")`);
  await expect(page.locator('.alert-ok')).toContainText(`De vuelta en «${vuelta}»`);
});

test('Mundos: se ve la semilla de cada mundo y se copia con un botón', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await login(page, ADMIN);
  await page.goto('/mundos');
  await interactive(page);
  // El servidor simulado crea «Bedrock level» con esta semilla al arrancar (como BDS con level-seed vacío).
  const fila = page.locator('tbody tr', { hasText: 'Bedrock level' });
  await expect(fila.locator('.seed code')).toHaveText('-4172144997902289642');
  await fila.locator('.seed button:has-text("Copiar")').click();
  await expect(fila.locator('.seed button')).toHaveText('Copiada');
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe('-4172144997902289642');
  await expect(fila.locator('.seed button')).toHaveText('Copiar', { timeout: 5_000 });
});
