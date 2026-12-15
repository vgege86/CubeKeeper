// Botones «Copiar»: <button data-copy="texto">. El portapapeles moderno solo existe con HTTPS o en localhost; por la
// red de casa (http://IP) se copia con un cuadro de texto oculto.
document.addEventListener('click', async e => {
  const button = e.target.closest('[data-copy]');
  if (!button) return;
  const text = button.getAttribute('data-copy');
  let ok = false;
  try {
    if (navigator.clipboard && window.isSecureContext) {
      await navigator.clipboard.writeText(text);
      ok = true;
    }
  } catch { /* se intenta de la otra forma */ }
  if (!ok) {
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();
    try { ok = document.execCommand('copy'); } catch { ok = false; }
    area.remove();
  }
  const label = button.dataset.label || button.textContent;
  button.dataset.label = label;
  button.textContent = ok ? 'Copiada' : 'No se pudo copiar';
  setTimeout(() => { button.textContent = button.dataset.label; }, 2000);
});
