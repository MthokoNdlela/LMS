import { Component, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { I18n, TranslatePipe } from '../../core/i18n';
import { LanguageSwitcher } from '../../shared/language-switcher';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule, RouterLink, TranslatePipe, LanguageSwitcher],
  template: `
    <a class="skip-link" href="#login-form">{{ 'site.skip' | t }}</a>
    <main class="auth-wrap">
      <form id="login-form" class="card auth-card" [formGroup]="form" (ngSubmit)="submit()" novalidate>
        <app-language-switcher />
        <h1>CyFin</h1>
        <p class="muted">{{ 'login.intro' | t }}</p>

        <div role="alert" aria-live="assertive">
          @if (error()) { <div class="alert error">{{ error() }}</div> }
        </div>

        <div class="field">
          <label for="username">{{ 'login.username' | t }}</label>
          <input id="username" formControlName="username" autocomplete="username" [attr.aria-invalid]="invalid('username')" />
        </div>
        <div class="field mt">
          <label for="password">{{ 'login.password' | t }}</label>
          <input id="password" type="password" formControlName="password" autocomplete="current-password" [attr.aria-invalid]="invalid('password')" />
        </div>

        <div class="actions">
          <button class="btn primary" type="submit" [disabled]="busy()">{{ 'login.submit' | t }}</button>
          <a class="btn" routerLink="/site/register">{{ 'login.create' | t }}</a>
        </div>
        <p class="mt"><a routerLink="/site/recover">{{ 'login.forgot' | t }}</a> &middot; <a routerLink="/site">{{ 'login.backToSite' | t }}</a></p>
      </form>
    </main>
  `,
})
export class Login {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  readonly returnUrl = input<string>();

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    username: ['', [Validators.required, Validators.minLength(3)]],
    password: ['', [Validators.required]],
  });

  protected invalid(name: 'username' | 'password'): 'true' | null {
    const c = this.form.controls[name];
    return c.invalid && c.touched ? 'true' : null;
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set(this.i18n.t('login.needBoth'));
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    const { username, password } = this.form.getRawValue();

    this.auth.login(username, password).subscribe({
      next: () => void this.router.navigateByUrl(this.returnUrl() || '/dashboard'),
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.busy.set(false);
      },
    });
  }
}
