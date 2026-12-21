import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { CodeSent, ConsumerProfile } from '../../core/models';
import { I18n, TranslatePipe } from '../../core/i18n';

// 10.2: prove the cell phone number and the email address with one-time codes.
@Component({
  selector: 'app-consumer-verify',
  imports: [RouterLink, TranslatePipe],
  template: `
    <div class="page">
      <div class="page-header"><h1>{{ 'verify.title' | t }}</h1><span class="sub">{{ 'verify.sub' | t }}</span></div>
      <div role="alert">@if (error()) { <div class="alert error">{{ error() }}</div> }</div>
      <div role="status" aria-live="polite">@if (message()) { <div class="alert success">{{ message() }}</div> }</div>

      @if (profile(); as p) {
        <div class="grid two">
          <section class="card" aria-labelledby="mob">
            <h2 id="mob">{{ 'verify.mobile' | t }}</h2>
            <p>{{ p.mobile }}</p>
            @if (p.mobileVerified) { <span class="badge good">{{ 'common.verified' | t }}</span> } @else {
              @if (mobileTest()) { <p class="alert warn">{{ 'verify.testMode' | t }} <strong>{{ mobileTest() }}</strong>.</p> }
              <div class="field"><label for="mcode">{{ 'verify.smsCode' | t }}</label><input #mcode id="mcode" inputmode="numeric" maxlength="6" autocomplete="one-time-code" /></div>
              <div class="actions">
                <button class="btn primary" type="button" [disabled]="busy()" (click)="verify(true, mcode.value)">{{ 'verify.verify' | t }}</button>
                <button class="btn" type="button" [disabled]="busy()" (click)="resend(true)">{{ 'verify.resend' | t }}</button>
              </div>
            }
          </section>
          <section class="card" aria-labelledby="mail">
            <h2 id="mail">{{ 'common.email' | t }}</h2>
            <p>{{ p.email }}</p>
            @if (p.emailVerified) { <span class="badge good">{{ 'common.verified' | t }}</span> } @else {
              @if (emailTest()) { <p class="alert warn">{{ 'verify.testMode' | t }} <strong>{{ emailTest() }}</strong>.</p> }
              <div class="field"><label for="ecode">{{ 'verify.emailCode' | t }}</label><input #ecode id="ecode" inputmode="numeric" maxlength="6" autocomplete="one-time-code" /></div>
              <div class="actions">
                <button class="btn primary" type="button" [disabled]="busy()" (click)="verify(false, ecode.value)">{{ 'verify.verify' | t }}</button>
                <button class="btn" type="button" [disabled]="busy()" (click)="resend(false)">{{ 'verify.resend' | t }}</button>
              </div>
            }
          </section>
        </div>
        @if (p.mobileVerified && p.emailVerified) {
          <div class="card mt"><p>{{ 'verify.both' | t }}</p>
            <a class="btn primary" routerLink="/account/preferences">{{ 'verify.choose' | t }}</a></div>
        }
      } @else { <p>{{ 'common.loading' | t }}</p> }
    </div>
  `,
})
export class ConsumerVerify implements OnInit {
  private readonly api = inject(Api);
  private readonly i18n = inject(I18n);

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
      next: () => { this.busy.set(false); this.message.set(this.i18n.t(mobile ? 'verify.mobileDone' : 'verify.emailDone')); this.load(); },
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
        this.message.set(this.i18n.t('verify.newCode', { to: r.sentTo }));
        (mobile ? this.mobileTest : this.emailTest).set(r.testCode);
      },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
