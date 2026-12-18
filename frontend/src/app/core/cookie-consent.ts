import { Injectable, signal } from '@angular/core';

export type CookieChoice = 'accepted' | 'declined' | null;

const KEY = 'lms.cookie-consent';

// The consumer's cookie choice. Only necessary cookies are used until they accept; analytics may start only after that.
@Injectable({ providedIn: 'root' })
export class CookieConsent {
  readonly choice = signal<CookieChoice>(read());

  get analyticsAllowed(): boolean {
    return this.choice() === 'accepted';
  }

  accept(): void {
    this.save('accepted');
  }

  decline(): void {
    this.save('declined');
  }

  reset(): void {
    try { localStorage.removeItem(KEY); } catch { /* storage can be blocked */ }
    this.choice.set(null);
  }

  private save(value: 'accepted' | 'declined'): void {
    try { localStorage.setItem(KEY, value); } catch { /* storage can be blocked */ }
    this.choice.set(value);
  }
}

function read(): CookieChoice {
  try {
    const v = localStorage.getItem(KEY);
    return v === 'accepted' || v === 'declined' ? v : null;
  } catch {
    return null;
  }
}
