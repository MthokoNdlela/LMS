import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { ConsumerRegisterBody, ConsumerRegisterResponse } from '../../core/models';

// 10.2 sign-up: name, identity number, cell phone and email. Nothing is pre-ticked.
@Component({
  selector: 'app-consumer-register',
  imports: [ReactiveFormsModule, RouterLink],
  styles: `
    :host { display: block; max-width: 560px; }
    h1 { color: #12355b; margin-top: 0; }
    .field { margin-top: 1rem; }
    label { display: block; font-weight: 600; margin-bottom: .25rem; }
    input, select { font: inherit; padding: .55rem; min-height: 44px; border: 1px solid #8a94a3; border-radius: 6px; width: 100%; box-sizing: border-box; }
    .hint { color: #4a5565; font-size: .9rem; }
    .check { display: flex; gap: .6rem; align-items: flex-start; font-weight: 400; }
    .check input { width: 22px; min-height: 22px; margin-top: .15rem; }
    .error { background: #fdeaea; color: #8a1c1c; padding: .6rem .8rem; border-radius: 6px; margin-top: 1rem; }
    .actions { margin-top: 1.25rem; display: flex; gap: .75rem; flex-wrap: wrap; align-items: center; }
    .btn { font: inherit; padding: .7rem 1.3rem; border-radius: 6px; border: 2px solid #12355b; background: #12355b; color: #fff; cursor: pointer; min-height: 44px; }
    .btn[disabled] { opacity: .6; }
  `,
  template: `
    <h1>Create your account</h1>
    <p>You need an account to apply. It takes about two minutes. We will send a code to your phone and to your email to check they are yours.</p>
    <p class="hint">We will never ask for your bank PIN, your online banking password or your bank card.</p>

    @if (error()) { <div class="error" role="alert">{{ error() }}</div> }

    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <div class="field"><label for="first">First name</label><input id="first" formControlName="firstName" autocomplete="given-name" /></div>
      <div class="field"><label for="last">Surname</label><input id="last" formControlName="lastName" autocomplete="family-name" /></div>
      <div class="field">
        <label for="id">South African identity number</label>
        <input id="id" formControlName="idNumber" inputmode="numeric" maxlength="13" autocomplete="off" />
        <span class="hint">13 digits. We check it, and your date of birth comes from it.</span>
      </div>
      <div class="field">
        <label for="mobile">Cell phone number</label>
        <input id="mobile" type="tel" formControlName="mobile" autocomplete="tel" />
        <span class="hint">For example 082 123 4567.</span>
      </div>
      <div class="field"><label for="email">Email address</label><input id="email" type="email" formControlName="email" autocomplete="email" /></div>
      <div class="field">
        <label for="password">Password</label>
        <input id="password" type="password" formControlName="password" autocomplete="new-password" />
        <span class="hint">At least 10 characters, with a capital letter, a small letter and a number. Do not use your name.</span>
      </div>
      @if (languages().length > 1) {
        <div class="field">
          <label for="language">Language for your documents</label>
          <select id="language" formControlName="language">@for (l of languages(); track l) { <option [value]="l">{{ languageName(l) }}</option> }</select>
        </div>
      }
      <div class="field">
        <label class="check" for="privacy">
          <input id="privacy" type="checkbox" formControlName="privacyAccepted" />
          <span>I have read the <a routerLink="/site/privacy" target="_blank" rel="noopener">privacy notice</a> and I understand how my information will be used.</span>
        </label>
      </div>
      <div class="actions">
        <button class="btn" type="submit" [disabled]="busy()">Create my account</button>
        <a routerLink="/login">I already have an account</a>
      </div>
    </form>
  `,
})
export class ConsumerRegister implements OnInit {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly languages = signal<string[]>(['en']);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    firstName: ['', Validators.required],
    lastName: ['', Validators.required],
    idNumber: ['', [Validators.required, Validators.pattern(/^\d{13}$/)]],
    mobile: ['', Validators.required],
    email: ['', [Validators.required, Validators.email]],
    password: ['', [Validators.required, Validators.minLength(10)]],
    language: ['en'],
    privacyAccepted: [false],
  });

  ngOnInit(): void {
    this.api.getJson<string[]>('consumer/languages').subscribe({ next: (v) => this.languages.set(v), error: () => undefined });
  }

  protected languageName(code: string): string {
    return ({ en: 'English', zu: 'isiZulu', af: 'Afrikaans', xh: 'isiXhosa', st: 'Sesotho' } as Record<string, string>)[code] ?? code;
  }

  protected submit(): void {
    const v = this.form.getRawValue();
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Please fill in every box. Your identity number has 13 digits and your password has at least 10 characters.');
      return;
    }
    if (!v.privacyAccepted) {
      this.error.set('Please tick the box to say you have read the privacy notice.');
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    const body: ConsumerRegisterBody = { ...v };
    this.api.postJson<ConsumerRegisterResponse>('consumer/register', body).subscribe({
      next: (r) => {
        this.auth.adopt(r);
        void this.router.navigate(['/account/verify'], { state: { mobileTestCode: r.mobileTestCode, emailTestCode: r.emailTestCode } });
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }
}
