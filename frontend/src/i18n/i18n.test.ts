import { describe, expect, it } from 'vitest';
import ar from '@/i18n/locales/ar.json';
import en from '@/i18n/locales/en.json';
import { changeLanguage } from '@/i18n';

function flatten(value: unknown, prefix = ''): string[] {
  if (typeof value !== 'object' || value === null) return [prefix];

  return Object.entries(value as Record<string, unknown>).flatMap(([key, child]) =>
    flatten(child, prefix ? `${prefix}.${key}` : key),
  );
}

function valueAt(source: unknown, path: string): unknown {
  return path.split('.').reduce<unknown>((current, segment) => {
    if (typeof current !== 'object' || current === null) return undefined;
    return (current as Record<string, unknown>)[segment];
  }, source);
}

describe('en/ar translations', () => {
  it('carry exactly the same keys', () => {
    expect(flatten(ar).sort()).toEqual(flatten(en).sort());
  });

  it('have no empty copy', () => {
    for (const source of [en, ar]) {
      for (const key of flatten(source)) {
        expect(String(valueAt(source, key)).trim(), key).not.toBe('');
      }
    }
  });

  it('keep the brand name in Arabic copy', () => {
    expect(ar.app.name).toBe('OptimaFY');
  });
});

describe('language switch', () => {
  it('flips the document to rtl for Arabic and back to ltr for English', async () => {
    await changeLanguage('ar');
    expect(document.documentElement.dir).toBe('rtl');
    expect(document.documentElement.lang).toBe('ar');

    await changeLanguage('en');
    expect(document.documentElement.dir).toBe('ltr');
    expect(document.documentElement.lang).toBe('en');
  });
});
