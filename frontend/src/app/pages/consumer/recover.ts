import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { I18n, TranslatePipe } from '../../core/i18n';

// 10.2 account recovery: a code to the email address on the account, then a new password.
@Component({
  selector: 'app-consumer-recover',
  imports: [RouterLink, TranslatePipe],
  styles: `
    :host { display: block; max-width: 520px; margin: .5rem auto 0; background: #fff; border: 1px solid #dbe3ee; border-radius: 20px; padding: 1.75rem 2rem; box-shadow: 0 1px 2px rgba(18,53,91,.06), 0 12px 32px rgba(18,53,91,.1); }
    h1 { color: #12355b; margin-top: 0; }
    .field { margin-top: 1rem; }
    label { display: block; font-weight: 600; margin-bottom: .25rem; }
    input { font: inherit; padding: .55rem; min-height: 44px; border: 1px solid #8a94a3; border-radius: 6px; width: 100%; box-sizing: border-box; }
    .hint { color: #4a5565; font-size: .9rem; }
    .error { background: #fdeaea; color: #8a1c1c; padding: .6rem .8rem; border-radius: 6px; margin-top: 1rem; }
    .ok { background: #e6f4ea; color: #1b5e20; padding: .6rem .8rem; border-radius: 6px; margin-top: 1rem; }
    .btn { font: inherit; margin-top: 1rem; padding: .7rem 1.3rem; border-radius: 999px; font-weight: 600; border: 2px solid #12355b; background: #12355b; color: #fff; cursor: pointer; min-height: 44px; }
    .btn[disabled] { opacity: .6; }
  `,
  template: `
    <h1>{{ 'recover.title' | t }}</h1>
    @if (error()) { <div class="error" role="alert">{{ error() }}</div> }
    @if (done()) {
      <div class="ok" role="status">{{ 'recover.done' | t }} <a routerLink="/login">{{ 'recover.signIn' | t }}</a>.</div>
    } @else if (!sent()) {
      <p>{{ 'recover.intro' | t }}</p>
      <div class="field"><label for="who">{{ 'common.email' | t }}</label><input #who id="who" type="email" autocomplete="email" /></div>
      <button class="btn" type="button" [disabled]="busy()" (click)="start(who.value)">{{ 'recover.send' | t }}</button>
    } @else {
      <p>{{ 'recover.sent' | t }}</p>
      <div class="field"><label for="code">{{ 'common.code' | t }}</label><input #code id="code" inputmode="numeric" maxlength="6" autocomplete="one-time-code" /></div>
      <div class="field">
        <label for="pw">{{ 'recover.newPassword' | t }}</label>
        <input #pw id="pw" type="password" autocomplete="new-password" aria-describedby="pw-hint" />
        <span class="hint" id="pw-hint">{{ 'common.passwordHint' | t }}</span>
      </div>
      <button class="btn" type="button" [disabled]="busy()" (click)="complete(code.value, pw.value)">{{ 'recover.change' | t }}</button>
    }
    <p style="margin-top:1.5rem"><a routerLink="/login">{{ 'recover.back' | t }}</a></p>
  `,
})
export class ConsumerRecover {
  private readonly api = inject(Api);
  private readonly i18n = inject(I18n);

  protected readonly busy = signal(false);
  protected readonly sent = signal(false);
  protected readonly done = signal(false);
  protected readonly error = signal<string | null>(null);
  private identifier = '';

  protected start(identifier: string): void {
    this.identifier = identifier.trim();
    if (!this.identifier) { this.error.set(this.i18n.t('recover.needEmail')); return; }
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson('consumer/recovery/start', { identifier: this.identifier }).subscribe({
      next: () => { this.busy.set(false); this.sent.set(true); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected complete(code: string, newPassword: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson('consumer/recovery/complete', { identifier: this.identifier, code, newPassword }).subscribe({
      next: () => { this.busy.set(false); this.done.set(true); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
