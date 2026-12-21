import { HttpClient } from '@angular/common/http';
import { Injectable, Pipe, PipeTransform, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Api } from './api';
import { AuthService } from './auth.service';

export type Dictionary = Record<string, string>;
export type Params = Record<string, string | number | null | undefined>;

// Change this whenever a dictionary file changes: the files are cached for a long time, and a new value makes every browser
// and the CDN fetch the new copy.
const DICTIONARY_VERSION = '20261221';

// The languages the screens are translated into. Adding one means adding public/assets/i18n/<code>.json and a line here.
export const LANGUAGES: { code: string; name: string }[] = [
  { code: 'en', name: 'English' },
  { code: 'zu', name: 'isiZulu' },
  { code: 'af', name: 'Afrikaans' },
];

const STORAGE_KEY = 'lms.language';

export function isSupported(code: string | null | undefined): code is string {
  return !!code && LANGUAGES.some((l) => l.code === code);
}

export function interpolate(text: string, params?: Params): string {
  if (!params) return text;
  return text.replace(/\{(\w+)\}/g, (whole, name: string) => (name in params ? String(params[name] ?? '') : whole));
}

// The chosen language first, then English, then the key itself so a gap is visible rather than blank.
export function lookup(key: string, chosen: Dictionary | undefined, english: Dictionary | undefined, params?: Params): string {
  return interpolate(chosen?.[key] ?? english?.[key] ?? key, params);
}

// Text content is translatable without code changes: the words live in JSON files that are copied to /assets/i18n.
@Injectable({ providedIn: 'root' })
export class I18n {
  private readonly http = inject(HttpClient);
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);

  readonly lang = signal<string>('en');
  readonly dictionaries = signal<Record<string, Dictionary>>({});
  readonly saved = signal<string | null>(null);

  t(key: string, params?: Params): string {
    const all = this.dictionaries();
    return lookup(key, all[this.lang()], all['en'], params);
  }

  // Loads English (the fallback) and the language the person used last, before the first screen is shown.
  async init(): Promise<void> {
    await this.load('en');
    const stored = read();
    if (isSupported(stored) && stored !== 'en') await this.use(stored, false);
    else this.apply('en');
  }

  // Applies a language. With save, a signed-in consumer's choice is also kept on their account (no extra check is needed).
  async use(code: string, save = true): Promise<void> {
    if (!isSupported(code)) return;
    await this.load(code);
    this.apply(code);
    try { localStorage.setItem(STORAGE_KEY, code); } catch { /* storage can be blocked */ }

    if (save && this.auth.isAuthenticated() && !this.auth.isStaff()) {
      this.api.putJson<{ message: string }>('consumer/ui-language', { language: code }).subscribe({
        next: (r) => this.saved.set(r.message),
        error: () => this.saved.set(null),
      });
    }
  }

  // After sign-in: the account's language wins over what this browser used last.
  syncFromAccount(): void {
    if (!this.auth.isAuthenticated() || this.auth.isStaff()) return;
    this.api.getJson<{ uiLanguage?: string }>('consumer/profile').subscribe({
      next: (p) => { if (isSupported(p.uiLanguage) && p.uiLanguage !== this.lang()) void this.use(p.uiLanguage, false); },
      error: () => undefined,
    });
  }

  private apply(code: string): void {
    this.lang.set(code);
    document.documentElement.lang = code;
  }

  private async load(code: string): Promise<void> {
    if (this.dictionaries()[code]) return;
    try {
      const dictionary = await firstValueFrom(this.http.get<Dictionary>(`assets/i18n/${code}.json`, { params: { v: DICTIONARY_VERSION } }));
      this.dictionaries.update((all) => ({ ...all, [code]: dictionary }));
    } catch {
      // A missing file leaves the English text in place.
    }
  }
}

function read(): string | null {
  try { return localStorage.getItem(STORAGE_KEY); } catch { return null; }
}

// {{ 'login.title' | t }} or {{ 'inbox.unread' | t: { count: n } }}. It is not pure because the language can change at any time.
@Pipe({ name: 't', pure: false })
export class TranslatePipe implements PipeTransform {
  private readonly i18n = inject(I18n);

  transform(key: string, params?: Params): string {
    return this.i18n.t(key, params);
  }
}
