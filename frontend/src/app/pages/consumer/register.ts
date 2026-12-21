import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { clearFormDraft, loadFormDraft, saveFormDraft } from '../../core/form-draft';
import { I18n, TranslatePipe } from '../../core/i18n';
import { ConsumerRegisterBody, ConsumerRegisterResponse } from '../../core/models';

const DRAFT = 'register';

// 10.2 sign-up: name, identity number, cell phone and email. Nothing is pre-ticked. What is typed (except the identity number,
// the password and the privacy tick) is kept on this device while the connection is poor, and removed once the account exists.
@Component({
  selector: 'app-consumer-register',
  imports: [ReactiveFormsModule, RouterLink, TranslatePipe],
  styles: `
    :host { display: block; max-width: 560px; margin: .5rem auto 0; background: #fff; border: 1px solid #dbe3ee; border-radius: 20px; padding: 1.75rem 2rem; box-shadow: 0 1px 2px rgba(18,53,91,.06), 0 12px 32px rgba(18,53,91,.1); }
    h1 { color: #12355b; margin-top: 0; }
    .field { margin-top: 1rem; }
    label { display: block; font-weight: 600; margin-bottom: .25rem; }
    input, select { font: inherit; padding: .55rem .7rem; min-height: 44px; border: 1px solid #5b6472; border-radius: 10px; width: 100%; box-sizing: border-box; }
    input[aria-invalid='true'] { border-color: #8a1c1c; border-width: 2px; }
    .hint { color: #4a5565; font-size: .9rem; }
    .check { display: flex; gap: .6rem; align-items: flex-start; font-weight: 400; }
    .check input { width: 22px; min-height: 22px; margin-top: .15rem; }
    .error { background: #fdeaea; color: #8a1c1c; padding: .6rem .8rem; border-radius: 6px; margin-top: 1rem; }
    .error ul { margin: .4rem 0 0; padding-left: 1.2rem; }
    .actions { margin-top: 1.25rem; display: flex; gap: .75rem; flex-wrap: wrap; align-items: center; }
    .btn { font: inherit; padding: .7rem 1.3rem; border-radius: 999px; font-weight: 600; border: 2px solid #12355b; background: #12355b; color: #fff; cursor: pointer; min-height: 44px; }
    .btn[disabled] { opacity: .6; }
    .trap { position: absolute; left: -10000px; width: 1px; height: 1px; overflow: hidden; }
  `,
  template: `
    <h1>{{ 'register.title' | t }}</h1>
    <p>{{ 'register.intro' | t }}</p>
    <p class="hint">{{ 'common.neverAsk' | t }}</p>

    <div role="alert" aria-live="assertive">
      @if (problems().length > 0) {
        <div class="error" tabindex="-1" id="error-summary">
          <strong>{{ 'common.fixThese' | t }}</strong>
          <ul>@for (p of problems(); track p.field) { <li><a [href]="'#' + p.field" (click)="focusField($event, p.field)">{{ p.message }}</a></li> }</ul>
        </div>
      }
      @if (error()) { <div class="error">{{ error() }}</div> }
    </div>
    @if (restored()) { <p class="hint" role="status">{{ 'common.restored' | t }}</p> }

    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <div class="field"><label for="first">{{ 'register.first' | t }}</label><input id="first" formControlName="firstName" autocomplete="given-name" [attr.aria-invalid]="invalid('firstName')" /></div>
      <div class="field"><label for="last">{{ 'register.last' | t }}</label><input id="last" formControlName="lastName" autocomplete="family-name" [attr.aria-invalid]="invalid('lastName')" /></div>
      <div class="field">
        <label for="idNumber">{{ 'register.id' | t }}</label>
        <input id="idNumber" formControlName="idNumber" inputmode="numeric" maxlength="13" autocomplete="off" aria-describedby="id-hint" [attr.aria-invalid]="invalid('idNumber')" />
        <span class="hint" id="id-hint">{{ 'register.idHint' | t }}</span>
      </div>
      <div class="field">
        <label for="mobile">{{ 'register.mobile' | t }}</label>
        <input id="mobile" type="tel" formControlName="mobile" autocomplete="tel" aria-describedby="mobile-hint" [attr.aria-invalid]="invalid('mobile')" />
        <span class="hint" id="mobile-hint">{{ 'register.mobileHint' | t }}</span>
      </div>
      <div class="field"><label for="email">{{ 'common.email' | t }}</label><input id="email" type="email" formControlName="email" autocomplete="email" [attr.aria-invalid]="invalid('email')" /></div>
      <div class="field">
        <label for="password">{{ 'register.password' | t }}</label>
        <input id="password" type="password" formControlName="password" autocomplete="new-password" aria-describedby="pw-hint" [attr.aria-invalid]="invalid('password')" />
        <span class="hint" id="pw-hint">{{ 'common.passwordHint' | t }} {{ 'register.noName' | t }}</span>
      </div>
      @if (languages().length > 1) {
        <div class="field">
          <label for="language">{{ 'register.language' | t }}</label>
          <select id="language" formControlName="language">@for (l of languages(); track l) { <option [value]="l">{{ languageName(l) }}</option> }</select>
        </div>
      }
      <div class="field">
        <label class="check" for="privacyAccepted">
          <input id="privacyAccepted" type="checkbox" formControlName="privacyAccepted" />
          <span>{{ 'register.privacyPrefix' | t }} <a routerLink="/site/privacy" target="_blank" rel="noopener">{{ 'register.privacyLink' | t }}</a> {{ 'register.privacySuffix' | t }}</span>
        </label>
      </div>
      <!-- A hidden field that people never see. A script fills it, and the server then refuses the form. -->
      <div class="trap" aria-hidden="true">
        <label for="website">Website</label>
        <input id="website" formControlName="website" tabindex="-1" autocomplete="off" />
      </div>
      <div class="actions">
        <button class="btn" type="submit" [disabled]="busy()">{{ 'register.submit' | t }}</button>
        <a routerLink="/login">{{ 'register.have' | t }}</a>
      </div>
    </form>
  `,
})
export class ConsumerRegister implements OnInit, OnDestroy {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);
  private readonly opened = Date.now();
  private saving?: Subscription;

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly problems = signal<{ field: string; message: string }[]>([]);
  protected readonly restored = signal(false);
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
    website: [''],
  });

  ngOnInit(): void {
    this.api.getJson<string[]>('consumer/languages').subscribe({ next: (v) => this.languages.set(v), error: () => undefined });

    const saved = loadFormDraft(localStorage, DRAFT);
    if (saved) {
      this.form.patchValue({ firstName: saved['firstName'], lastName: saved['lastName'], mobile: saved['mobile'], email: saved['email'] });
      this.restored.set(true);
    }
    this.saving = this.form.valueChanges.subscribe((v) => saveFormDraft(localStorage, DRAFT, v, ['idNumber', 'website', 'language']));
  }

  ngOnDestroy(): void {
    this.saving?.unsubscribe();
  }

  protected languageName(code: string): string {
    return ({ en: 'English', zu: 'isiZulu', af: 'Afrikaans', xh: 'isiXhosa', st: 'Sesotho' } as Record<string, string>)[code] ?? code;
  }

  protected invalid(name: keyof typeof this.form.controls): 'true' | null {
    const c = this.form.controls[name];
    return c.invalid && c.touched ? 'true' : null;
  }

  protected focusField(event: Event, id: string): void {
    event.preventDefault();
    document.getElementById(id)?.focus();
  }

  // Every problem is listed in one summary that is announced, with a link to each field.
  private collectProblems(): { field: string; message: string }[] {
    const c = this.form.controls;
    const t = (k: string) => this.i18n.t(k);
    const list: { field: string; message: string }[] = [];
    if (c.firstName.invalid) list.push({ field: 'first', message: t('register.errFirst') });
    if (c.lastName.invalid) list.push({ field: 'last', message: t('register.errLast') });
    if (c.idNumber.invalid) list.push({ field: 'idNumber', message: t('register.errId') });
    if (c.mobile.invalid) list.push({ field: 'mobile', message: t('register.errMobile') });
    if (c.email.invalid) list.push({ field: 'email', message: t('register.errEmail') });
    if (c.password.invalid) list.push({ field: 'password', message: t('register.errPassword') });
    if (!c.privacyAccepted.value) list.push({ field: 'privacyAccepted', message: t('register.errPrivacy') });
    return list;
  }

  protected submit(): void {
    this.form.markAllAsTouched();
    const problems = this.collectProblems();
    this.problems.set(problems);
    this.error.set(null);
    if (problems.length > 0) {
      setTimeout(() => document.getElementById('error-summary')?.focus());
      return;
    }

    this.busy.set(true);
    const v = this.form.getRawValue();
    const body: ConsumerRegisterBody = {
      firstName: v.firstName, lastName: v.lastName, idNumber: v.idNumber, mobile: v.mobile, email: v.email, password: v.password,
      language: v.language, privacyAccepted: v.privacyAccepted, website: v.website, secondsOnForm: Math.round((Date.now() - this.opened) / 100) / 10,
    };
    this.api.postJson<ConsumerRegisterResponse>('consumer/register', body).subscribe({
      next: (r) => {
        clearFormDraft(localStorage, DRAFT);
        this.auth.adopt(r);
        // The screen language the person chose is saved to the new account.
        void this.i18n.use(this.i18n.lang());
        void this.router.navigate(['/account/verify'], { state: { mobileTestCode: r.mobileTestCode, emailTestCode: r.emailTestCode } });
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }
}
