// Mapa en vivo: convierte un clic en coordenadas del mundo (el viewBox del SVG ya está en bloques).
export function toWorld(svg, clientX, clientY) {
  if (!svg || !svg.getScreenCTM) return null;
  const pt = svg.createSVGPoint();
  pt.x = clientX;
  pt.y = clientY;
  const ctm = svg.getScreenCTM();
  if (!ctm) return null;
  const p = pt.matrixTransform(ctm.inverse());
  return [Math.floor(p.x), Math.floor(p.y)];
}
