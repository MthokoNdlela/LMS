import en from '../../../public/assets/i18n/en.json';
import af from '../../../public/assets/i18n/af.json';
import zu from '../../../public/assets/i18n/zu.json';
import { LANGUAGES, interpolate, lookup } from './i18n';

// The dictionaries live in public/assets/i18n. English is the master: every other language must have exactly its keys.
const dictionaries: Record<string, Record<string, string>> = { en, af, zu };

function load(code: string): Record<string, string> {
  return dictionaries[code];
}

describe('translations', () => {
  const english = load('en');
  const others = LANGUAGES.filter((l) => l.code !== 'en');

  it('has a dictionary for every language that is offered', () => {
    expect(LANGUAGES.map((l) => l.code).sort()).toEqual(Object.keys(dictionaries).sort());
  });
  it('offers more than one language', () => {
    expect(others.length).toBeGreaterThan(0);
  });

  for (const language of others) {
    it(`${language.code} has every English key and no extra ones`, () => {
      const other = load(language.code);
      const missing = Object.keys(english).filter((k) => !(k in other));
      const extra = Object.keys(other).filter((k) => !(k in english));

      expect(missing).toEqual([]);
      expect(extra).toEqual([]);
    });

    it(`${language.code} keeps every {placeholder} that the English text has`, () => {
      const other = load(language.code);
      const names = (text: string): string[] => [...text.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();
      const broken = Object.keys(english).filter((k) => k in other && JSON.stringify(names(english[k])) !== JSON.stringify(names(other[k])));

      expect(broken).toEqual([]);
    });

    it(`${language.code} has no empty text`, () => {
      expect(Object.entries(load(language.code)).filter(([, v]) => !v.trim()).map(([k]) => k)).toEqual([]);
    });
  }

  it('falls back to English, then to the key, and fills placeholders', () => {
    expect(lookup('a', { a: 'Hallo' }, { a: 'Hello' })).toBe('Hallo');
    expect(lookup('a', {}, { a: 'Hello' })).toBe('Hello');
    expect(lookup('missing', {}, {})).toBe('missing');
    expect(interpolate('Pay {amount} by {day}', { amount: 'R10', day: null })).toBe('Pay R10 by ');
    expect(interpolate('Keep {unknown}', { other: 1 })).toBe('Keep {unknown}');
  });
});
