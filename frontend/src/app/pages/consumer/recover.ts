import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';

// 10.2 account recovery: a code to the email address on the account, then a new password.
@Component({
  selector: 'app-consumer-recover',
  imports: [RouterLink],
  styles: `
    :host { display: block; max-width: 520px; }
    h1 { color: #12355b; margin-top: 0; }
    .field { margin-top: 1rem; }
    label { display: block; font-weight: 600; margin-bottom: .25rem; }
    input { font: inherit; padding: .55rem; min-height: 44px; border: 1px solid #8a94a3; border-radius: 6px; width: 100%; box-sizing: border-box; }
    .hint { color: #4a5565; font-size: .9rem; }
    .error { background: #fdeaea; color: #8a1c1c; padding: .6rem .8rem; border-radius: 6px; margin-top: 1rem; }
    .ok { background: #e6f4ea; color: #1b5e20; padding: .6rem .8rem; border-radius: 6px; margin-top: 1rem; }
    .btn { font: inherit; margin-top: 1rem; padding: .7rem 1.3rem; border-radius: 6px; border: 2px solid #12355b; background: #12355b; color: #fff; cursor: pointer; min-height: 44px; }
    .btn[disabled] { opacity: .6; }
  `,
  template: `
    <h1>Reset your password</h1>
    @if (error()) { <div class="error" role="alert">{{ error() }}</div> }
    @if (done()) {
      <div class="ok" role="status">Your password has been changed. <a routerLink="/login">Sign in</a>.</div>
    } @else if (!sent()) {
      <p>Enter the email address you signed up with. We will send a code to it.</p>
      <div class="field"><label for="who">Email address</label><input #who id="who" type="email" autocomplete="email" /></div>
      <button class="btn" type="button" [disabled]="busy()" (click)="start(who.value)">Send me a code</button>
    } @else {
      <p>If there is an account for that email address, we have sent a code to it. Enter it below with your new password.</p>
      <div class="field"><label for="code">Code</label><input #code id="code" inputmode="numeric" maxlength="6" autocomplete="one-time-code" /></div>
      <div class="field">
        <label for="pw">New password</label>
        <input #pw id="pw" type="password" autocomplete="new-password" />
        <span class="hint">At least 10 characters, with a capital letter, a small letter and a number.</span>
      </div>
      <button class="btn" type="button" [disabled]="busy()" (click)="complete(code.value, pw.value)">Change my password</button>
    }
    <p style="margin-top:1.5rem"><a routerLink="/login">Back to sign in</a></p>
  `,
})
export class ConsumerRecover {
  private readonly api = inject(Api);

  protected readonly busy = signal(false);
  protected readonly sent = signal(false);
  protected readonly done = signal(false);
  protected readonly error = signal<string | null>(null);
  private identifier = '';

  protected start(identifier: string): void {
    this.identifier = identifier.trim();
    if (!this.identifier) { this.error.set('Enter your email address.'); return; }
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
