// Stateless exact-match reference lookup. No generated grammar or fuzzy guessing.
export function planPhrase(text, manifest, locale = 'LIBRAS-BR') {
  if (locale !== 'LIBRAS-BR') return null;
  const normalized = text.trim().normalize('NFC');
  const found = Object.hasOwn(manifest.phrases, normalized) ? manifest.phrases[normalized] : null;
  if (!found?.length) return null;
  return {
    text: normalized,
    targetLocale: locale,
    source: 'VLibrasBD-v2 exact reference',
    status: 'EXPERIMENTAL_UNREVIEWED',
    items: found.map(item=>({...item})),
  };
}
