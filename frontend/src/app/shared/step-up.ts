import { Component, inject, output, signal } from '@angular/core';
import { Api } from '../core/api';
import { apiError } from '../core/errors';
import { CodeSent } from '../core/models';

// A fresh security check: a code is sent to the consumer's cell phone and, once it is right, a token that works once is
// handed to the page. The page removes this component when the token has been used, so the next change asks again.
@Component({
  selector: 'app-step-up',
  template: `
    <div class="card" role="group" aria-labelledby="stepup-title">
      <h3 id="stepup-title">First, a security check</h3>
      <p class="muted">We send a code to your cell phone to check it is you. Never share it with anyone. We will never ask for your PIN or your bank password.</p>
      <div aria-live="polite">
        @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
        @if (sent()) { <p role="status">We sent a code to {{ sentTo() }}. It works for 10 minutes.</p> }
        @if (testCode()) { <p class="alert info">Test mode: no message is sent. Your code is <strong>{{ testCode() }}</strong>.</p> }
      </div>
      @if (!sent()) {
        <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="send()">Send me a code</button></div>
      } @else {
        <div class="row">
          <label for="stepup-code" class="muted">Code</label>
          <input #code id="stepup-code" inputmode="numeric" maxlength="6" autocomplete="one-time-code" />
          <button class="btn primary" type="button" [disabled]="busy()" (click)="verify(code.value)">Check the code</button>
          <button class="btn" type="button" [disabled]="busy()" (click)="send()">Send a new code</button>
        </div>
      }
    </div>
  `,
  styles: `.btn { min-height: 44px; } input { min-height: 44px; }`,
})
export class StepUp {
  private readonly api = inject(Api);

  readonly verified = output<string>();
  protected readonly sent = signal(false);
  protected readonly sentTo = signal('');
  protected readonly testCode = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected send(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<CodeSent>('consumer/step-up/start').subscribe({
      next: (r) => { this.busy.set(false); this.sent.set(true); this.sentTo.set(r.sentTo); this.testCode.set(r.testCode); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected verify(code: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<{ token: string }>('consumer/step-up/verify', { code }).subscribe({
      next: (r) => { this.busy.set(false); this.verified.emit(r.token); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
