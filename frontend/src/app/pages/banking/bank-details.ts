import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { BANK_ACCOUNT_TYPES, BankAccountScreen, BankAccountView } from '../../core/payments';
import { Badge } from '../../shared/badge';
import { StepUp } from '../../shared/step-up';

// 10.8: the consumer's own bank account. It is checked with the bank, and the name on it must match the name on their
// identity. Changing it needs a fresh security code and the new account is checked again.
@Component({
  selector: 'app-bank-details',
  imports: [DatePipe, RouterLink, Badge, StepUp],
  template: `
    <div class="page">
      <div class="page-header"><h1>My bank account</h1><span class="sub">Where we pay your loan</span></div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }

      @if (screen(); as s) {
        <div class="alert info">{{ s.notice }}</div>

        @if (s.current; as c) {
          <section class="card" aria-labelledby="cur-title">
            <h2 id="cur-title">My account now</h2>
            <dl class="details">
              <dt>Bank</dt><dd>{{ c.bankName }}</dd>
              <dt>Account</dt><dd>{{ c.accountMasked }} ({{ typeLabel(c) }})</dd>
              <dt>Branch code</dt><dd>{{ c.branchCode }}</dd>
              <dt>Account holder</dt><dd>{{ c.holderName }}</dd>
              <dt>Check</dt><dd><app-badge [value]="c.status" /> <span aria-live="polite">{{ c.message }}</span></dd>
              @if (c.verifiedAt) { <dt>Checked on</dt><dd>{{ c.verifiedAt | date: 'mediumDate' }}</dd> }
            </dl>
            @if (c.status === 'Verified') {
              <p>Next: <a routerLink="/loans">choose your loan to set up your debit order or see your payout</a>.</p>
            }
          </section>
        }

        <section class="card mt" aria-labelledby="form-title">
          <h2 id="form-title">{{ s.current ? 'Change my bank account' : 'Add my bank account' }}</h2>
          <p class="muted">Use an account in your own name. We do not accept joint or business accounts. We check the account with your bank before we pay anything.</p>

          @if (s.changeNeedsStepUp && !token()) {
            <app-step-up (verified)="token.set($event)" />
          } @else {
            @if (s.changeNeedsStepUp) { <p role="status"><span class="badge good">Checked</span> You can make one change now.</p> }
            <div class="form-grid">
              <div class="field"><label for="bank">Bank</label><input #bank id="bank" autocomplete="off" maxlength="100" /></div>
              <div class="field"><label for="branch">Branch code (6 digits)</label><input #branch id="branch" inputmode="numeric" maxlength="10" autocomplete="off" /></div>
              <div class="field"><label for="acc">Account number</label><input #acc id="acc" inputmode="numeric" maxlength="40" autocomplete="off" /></div>
              <div class="field">
                <label for="type">Type of account</label>
                <select #type id="type">@for (t of types; track t.value) { <option [value]="t.value">{{ t.label }}</option> }</select>
              </div>
              <div class="field"><label for="holder">Account holder, as the bank shows it</label><input #holder id="holder" autocomplete="name" maxlength="200" /></div>
            </div>
            <div class="actions">
              <button class="btn primary" type="button" [disabled]="busy()" (click)="save(bank.value, branch.value, acc, type.value, holder.value)">
                {{ s.current ? 'Change and check my account' : 'Save and check my account' }}
              </button>
            </div>
          }
        </section>

        @if (s.earlierAccounts > 0) { <p class="muted mt">You have changed your account {{ s.earlierAccounts }} time(s) before. We keep the history for your protection.</p> }
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `.btn { min-height: 44px; } input, select { min-height: 44px; }`,
})
export class BankDetails implements OnInit {
  private readonly api = inject(Api);

  protected readonly types = BANK_ACCOUNT_TYPES;
  protected readonly screen = signal<BankAccountScreen | null>(null);
  protected readonly token = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  private load(): void {
    this.api.getJson<BankAccountScreen>('banking/bank-account').subscribe({ next: (s) => this.screen.set(s), error: (e: unknown) => this.error.set(apiError(e)) });
  }

  protected typeLabel(c: BankAccountView): string {
    return this.types.find((t) => t.value === c.accountType)?.label ?? c.accountType;
  }

  protected save(bankName: string, branchCode: string, account: HTMLInputElement, accountType: string, holderName: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.putJson<BankAccountView>('banking/bank-account', {
      bankName, branchCode, accountNumber: account.value, accountType, holderName, stepUpToken: this.token(),
    }).subscribe({
      next: () => { this.busy.set(false); account.value = ''; this.token.set(null); this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
