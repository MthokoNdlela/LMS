import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { CodeSent, ConsumerProfile } from '../../core/models';

// 10.2: prove the cell phone number and the email address with one-time codes.
@Component({
  selector: 'app-consumer-verify',
  imports: [RouterLink],
  template: `
    <div class="page">
      <div class="page-header"><h1>Check your contact details</h1><span class="sub">We sent a code to your phone and to your email. Each code works for 10 minutes.</span></div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (message()) { <div class="alert success" role="status">{{ message() }}</div> }

      @if (profile(); as p) {
        <div class="grid two">
          <section class="card" aria-labelledby="mob">
            <h2 id="mob">Cell phone</h2>
            <p>{{ p.mobile }}</p>
            @if (p.mobileVerified) { <span class="badge good">Verified</span> } @else {
              @if (mobileTest()) { <p class="alert warn">Test mode: no message is sent. Your code is <strong>{{ mobileTest() }}</strong>.</p> }
              <div class="field"><label for="mcode">Code from the SMS</label><input #mcode id="mcode" inputmode="numeric" maxlength="6" autocomplete="one-time-code" /></div>
              <div class="actions">
                <button class="btn primary" type="button" [disabled]="busy()" (click)="verify(true, mcode.value)">Verify</button>
                <button class="btn" type="button" [disabled]="busy()" (click)="resend(true)">Send a new code</button>
              </div>
            }
          </section>
          <section class="card" aria-labelledby="mail">
            <h2 id="mail">Email</h2>
            <p>{{ p.email }}</p>
            @if (p.emailVerified) { <span class="badge good">Verified</span> } @else {
              @if (emailTest()) { <p class="alert warn">Test mode: no message is sent. Your code is <strong>{{ emailTest() }}</strong>.</p> }
              <div class="field"><label for="ecode">Code from the email</label><input #ecode id="ecode" inputmode="numeric" maxlength="6" autocomplete="one-time-code" /></div>
              <div class="actions">
                <button class="btn primary" type="button" [disabled]="busy()" (click)="verify(false, ecode.value)">Verify</button>
                <button class="btn" type="button" [disabled]="busy()" (click)="resend(false)">Send a new code</button>
              </div>
            }
          </section>
        </div>
        @if (p.mobileVerified && p.emailVerified) {
          <div class="card mt"><p>Both are verified. Next, tell us how you want to receive your documents and notices.</p>
            <a class="btn primary" routerLink="/account/preferences">Choose my preferences</a></div>
        }
      } @else { <p>Loading…</p> }
    </div>
  `,
})
export class ConsumerVerify implements OnInit {
  private readonly api = inject(Api);

  protected readonly profile = signal<ConsumerProfile | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  // The codes shown in test mode arrive through the sign-up page.
  protected readonly mobileTest = signal<string | null>((history.state as { mobileTestCode?: string } | null)?.mobileTestCode ?? null);
  protected readonly emailTest = signal<string | null>((history.state as { emailTestCode?: string } | null)?.emailTestCode ?? null);

  ngOnInit(): void {
    this.load();
  }

  private load(): void {
    this.api.getJson<ConsumerProfile>('consumer/profile').subscribe({ next: (p) => this.profile.set(p), error: (e) => this.error.set(apiError(e)) });
  }

  protected verify(mobile: boolean, code: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.api.postJson('consumer/verify', { mobile, code }).subscribe({
      next: () => { this.busy.set(false); this.message.set(mobile ? 'Your cell phone number is verified.' : 'Your email address is verified.'); this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected resend(mobile: boolean): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.api.postJson<CodeSent>('consumer/verify/send', { mobile }).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.message.set(`A new code was sent to ${r.sentTo}.`);
        (mobile ? this.mobileTest : this.emailTest).set(r.testCode);
      },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
