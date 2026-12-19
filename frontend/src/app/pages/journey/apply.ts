import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Observable, Subscription, debounceTime } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { humanize } from '../../core/format';
import {
  CostSummary, Draft, JourneyConfig, amountTermError, clearLocalDraft, loadLocalDraft, newSubmissionKey, saveLocalDraft,
} from '../../core/journey';
import { IdleGuard } from './idle-guard';

const STEPS = ['Amount', 'About you', 'Money', 'Declarations', 'Evidence', 'Review'];
const UPLOAD_TYPES = ['application/pdf', 'image/png', 'image/jpeg'];

// 10.3: the online application in six steps. Each step is saved on the server as the person goes on, and also kept on
// this device. Nothing is pre-ticked and every limit is checked again by the API.
@Component({
  selector: 'app-apply',
  imports: [ReactiveFormsModule, RouterLink, DecimalPipe, DatePipe, IdleGuard],
  template: `
    <app-idle-guard />
    <div class="page">
      <div class="page-header">
        <h1>Apply for a loan</h1>
        <span class="sub">Step {{ step() }} of 6: {{ stepName() }}. You can stop at any time and carry on later.</span>
      </div>

      @if (offline()) {
        <div class="alert info" role="status">
          We could not reach the server. What you typed is kept on this device, and we will save it again when you are back online.
        </div>
      }
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (notice()) { <div class="alert success" role="status">{{ notice() }}</div> }

      @if (config(); as c) {
        @if (!c.acceptingApplications) {
          <div class="card"><h2>We are not taking applications at the moment</h2><p>{{ c.holdingMessage }}</p></div>
        } @else {
          <ol class="steps" aria-label="Progress">
            @for (name of steps; track name; let i = $index) {
              <li [class.current]="step() === i + 1" [class.done]="step() > i + 1" [attr.aria-current]="step() === i + 1 ? 'step' : null">
                <span class="n">{{ i + 1 }}</span> {{ name }}
              </li>
            }
          </ol>

          <form [formGroup]="form" (ngSubmit)="$event.preventDefault()" novalidate>
            @switch (step()) {
              @case (1) {
                <section class="card" aria-labelledby="s1">
                  <h2 id="s1">How much do you need?</h2>
                  <details class="help"><summary>Need help?</summary>
                    <p>You can borrow between R{{ c.minAmount | number: '1.0-0' }} and R{{ c.maxAmount | number: '1.0-0' }}, and pay it back over 1 to {{ c.maxTermMonths }} months.
                      The cost is shown below as you type. You pay nothing to apply.</p>
                  </details>
                  <div class="form-grid">
                    <div class="field">
                      <label for="amount">Amount you want (rand)</label>
                      <input id="amount" type="number" inputmode="decimal" formControlName="amount" [attr.aria-invalid]="limitError() ? 'true' : null" aria-describedby="limit-msg" />
                    </div>
                    <div class="field">
                      <label for="term">Number of months to pay it back</label>
                      <input id="term" type="number" inputmode="numeric" formControlName="term" [attr.aria-invalid]="limitError() ? 'true' : null" aria-describedby="limit-msg" />
                    </div>
                    <div class="field wide">
                      <label for="purpose">What is the money for? (optional)</label>
                      <input id="purpose" formControlName="purpose" maxlength="500" />
                    </div>
                  </div>
                  <p id="limit-msg" class="error-text" role="alert" aria-live="polite">{{ limitError() }}</p>

                  @if (cost(); as k) {
                    <div class="cost" aria-live="polite">
                      <h3>What this loan would cost</h3>
                      <table class="table">
                        <tbody>
                          <tr><td>You receive</td><td class="num">R{{ k.principal | number: '1.2-2' }}</td></tr>
                          <tr><td>Interest rate</td><td class="num">{{ k.monthlyRatePercent }}% a month</td></tr>
                          <tr><td>Interest in total</td><td class="num">R{{ k.totalInterest | number: '1.2-2' }}</td></tr>
                          <tr><td>Initiation fee (once)</td><td class="num">R{{ k.initiationFee | number: '1.2-2' }}</td></tr>
                          <tr><td>Service fee</td><td class="num">R{{ k.serviceFeePerMonth | number: '1.2-2' }} a month</td></tr>
                          @if (k.vatOnFees > 0) { <tr><td>VAT on fees</td><td class="num">R{{ k.vatOnFees | number: '1.2-2' }}</td></tr> }
                          <tr><td><strong>Total cost of the loan</strong></td><td class="num"><strong>R{{ k.totalCostOfCredit | number: '1.2-2' }}</strong></td></tr>
                          <tr><td><strong>You pay back in total</strong></td><td class="num"><strong>R{{ k.totalRepayable | number: '1.2-2' }}</strong></td></tr>
                          <tr><td>First payment</td><td class="num">R{{ k.firstInstalment | number: '1.2-2' }}</td></tr>
                        </tbody>
                      </table>
                      <p class="muted">{{ k.note }}</p>
                    </div>
                  }
                </section>
              }

              @case (2) {
                <section class="card" aria-labelledby="s2">
                  <h2 id="s2">About you</h2>
                  <details class="help"><summary>Need help?</summary>
                    <p>We filled in what we already know. Your name, identity number, phone number and email come from your account.
                      To change your phone number or email, use <a routerLink="/account/preferences">My preferences</a>.</p>
                  </details>
                  @if (draft(); as d) {
                    <p class="muted">{{ d.personal.firstName }} {{ d.personal.lastName }} &middot; ID {{ d.personal.maskedId }} &middot; {{ d.personal.mobile }} &middot; {{ d.personal.email }}</p>
                  }
                  <div class="form-grid">
                    <div class="field">
                      <label for="employment">Your work situation</label>
                      <select id="employment" formControlName="employment">
                        <option value="Employed">I work for an employer</option>
                        <option value="SelfEmployed">I run my own business</option>
                        <option value="Unemployed">I am not working</option>
                        <option value="Other">Something else</option>
                      </select>
                    </div>
                    <div class="field">
                      <label for="employer">Name of employer or business</label>
                      <input id="employer" formControlName="employerName" maxlength="200" autocomplete="organization" />
                    </div>
                    <div class="field wide">
                      <label for="line1">Street address</label>
                      <input id="line1" formControlName="addressLine1" maxlength="200" autocomplete="address-line1" [attr.aria-invalid]="bad('addressLine1')" />
                      @if (bad('addressLine1')) { <span class="error">Enter your street address.</span> }
                    </div>
                    <div class="field"><label for="line2">Suburb (optional)</label><input id="line2" formControlName="addressLine2" maxlength="200" autocomplete="address-line2" /></div>
                    <div class="field">
                      <label for="city">Town or city</label>
                      <input id="city" formControlName="city" maxlength="100" autocomplete="address-level2" [attr.aria-invalid]="bad('city')" />
                      @if (bad('city')) { <span class="error">Enter your town or city.</span> }
                    </div>
                    <div class="field">
                      <label for="code">Postal code</label>
                      <input id="code" formControlName="postalCode" inputmode="numeric" maxlength="4" autocomplete="postal-code" [attr.aria-invalid]="bad('postalCode')" />
                      @if (bad('postalCode')) { <span class="error">Enter your four digit postal code.</span> }
                    </div>
                  </div>
                </section>
              }

              @case (3) {
                <section class="card" aria-labelledby="s3">
                  <h2 id="s3">Your money each month</h2>
                  <details class="help"><summary>Need help?</summary>
                    <p>We have to check that you can afford the loan. Give your income <em>before</em> tax is taken off, then the tax and other deductions,
                      then what you spend on living costs, and what you already pay on other debts. If you share costs with others in your household, tick the box.
                      If your pay changes from month to month, give the last three months.</p>
                  </details>
                  <div class="form-grid">
                    <div class="field">
                      <label for="incomeType">How do you earn your money?</label>
                      <select id="incomeType" formControlName="incomeType">
                        <option value="Salaried">I get a salary</option>
                        <option value="NonSalaried">I get money, but not a salary</option>
                        <option value="SelfEmployed">I work for myself</option>
                      </select>
                    </div>
                    <div class="field">
                      <label for="gross">Income each month before tax (rand)</label>
                      <input id="gross" type="number" inputmode="decimal" formControlName="grossMonthlyIncome" [attr.aria-invalid]="bad('grossMonthlyIncome')" />
                      @if (bad('grossMonthlyIncome')) { <span class="error">Enter your income each month.</span> }
                    </div>
                    <div class="field">
                      <label for="statutory">Tax and other deductions each month (rand)</label>
                      <input id="statutory" type="number" inputmode="decimal" formControlName="statutoryDeductions" />
                      <span class="hint">Tax, UIF, pension. Use 0 if there are none.</span>
                    </div>
                    <div class="field">
                      <label for="expenses">Living costs each month (rand)</label>
                      <input id="expenses" type="number" inputmode="decimal" formControlName="declaredExpenses" />
                      <span class="hint">Rent, food, transport, school fees, and so on.</span>
                    </div>
                    <div class="field">
                      <label for="obligations">Payments on other debts each month (rand)</label>
                      <input id="obligations" type="number" inputmode="decimal" formControlName="declaredObligations" />
                      <span class="hint">Loans, store accounts, credit cards. Use 0 if none.</span>
                    </div>
                    <div class="field">
                      <label for="periods">Income in each of the last three months (optional)</label>
                      <input id="periods" formControlName="payPeriods" placeholder="For example 5000, 6200, 4800" />
                      <span class="hint">Only if your income changes. Separate the amounts with commas.</span>
                    </div>
                    <div class="field wide"><label class="check"><input type="checkbox" formControlName="householdShared" /> I share household costs with other people</label></div>
                    <div class="field wide"><label class="check"><input type="checkbox" formControlName="businessPurpose" /> The money is for my business</label></div>
                    @if (form.controls.businessPurpose.value) {
                      <div class="field">
                        <label for="revenue">What do you expect the business to earn each month? (rand)</label>
                        <input id="revenue" type="number" inputmode="decimal" formControlName="businessRevenueEstimate" />
                      </div>
                      <div class="field wide">
                        <label for="basis">Why do you expect this?</label>
                        <textarea id="basis" formControlName="businessBasis" rows="3" maxlength="1000"></textarea>
                      </div>
                    }
                  </div>
                </section>
              }

              @case (4) {
                <section class="card" aria-labelledby="s4">
                  <h2 id="s4">A few questions about your legal position</h2>
                  <details class="help"><summary>Need help?</summary>
                    <p>The law asks us to check these before we lend. Please answer every question. Your answers are kept with the version of the wording
                      ({{ c.declarationVersion }}) and the time you gave them. Nothing is chosen for you.</p>
                  </details>
                  <fieldset class="question">
                    <legend>{{ c.courtOrderText }}</legend>
                    <label class="option"><input type="radio" name="court" [value]="true" formControlName="courtOrder" /> Yes</label>
                    <label class="option"><input type="radio" name="court" [value]="false" formControlName="courtOrder" /> No</label>
                  </fieldset>
                  <fieldset class="question">
                    <legend>{{ c.debtReviewText }}</legend>
                    <label class="option"><input type="radio" name="review" [value]="true" formControlName="debtReview" /> Yes</label>
                    <label class="option"><input type="radio" name="review" [value]="false" formControlName="debtReview" /> No</label>
                  </fieldset>
                  <div class="question">
                    <label class="option"><input type="checkbox" formControlName="adult" /> {{ c.adultText }}</label>
                  </div>
                  <div class="question">
                    <label class="option"><input type="checkbox" formControlName="truth" /> {{ c.truthText }}</label>
                  </div>
                </section>
              }

              @case (5) {
                <section class="card" aria-labelledby="s5">
                  <h2 id="s5">Proof of your income</h2>
                  <details class="help"><summary>Need help?</summary>
                    <p>Upload clear copies: three payslips if you get a salary, or bank statements, or your latest financial statements if you work for yourself.
                      We also need a copy of your ID and proof of where you live. Files must be PDF, PNG or JPEG, up to {{ c.maxUploadBytes / 1048576 | number: '1.0-0' }} MB.
                      <strong>Never send us your bank PIN or online banking password.</strong> We will never ask for them.</p>
                  </details>
                  <div class="form-grid">
                    <div class="field">
                      <label for="doctype">What is this file?</label>
                      <select id="doctype" #doctype>
                        <option value="Payslip">Payslip</option>
                        <option value="BankStatement">Bank statement</option>
                        <option value="ProofOfIncome">Other proof of income</option>
                        <option value="FinancialStatement">Financial statement</option>
                        <option value="IdDocument">Copy of my ID</option>
                        <option value="ProofOfAddress">Proof of address</option>
                      </select>
                    </div>
                    <div class="field">
                      <label for="file">Choose a file</label>
                      <input id="file" type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg" #file />
                    </div>
                  </div>
                  <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="upload(doctype.value, file)">Upload this file</button></div>

                  @if (draft(); as d) {
                    @if (d.documents.length === 0) { <p class="muted">You have not uploaded anything yet.</p> } @else {
                      <table class="table mt">
                        <thead><tr><th>File</th><th>Type</th><th class="num">Size</th><th>Status</th></tr></thead>
                        <tbody>
                          @for (doc of d.documents; track doc.id) {
                            <tr><td>{{ doc.fileName }}</td><td>{{ humanize(doc.type) }}</td><td class="num">{{ doc.sizeBytes / 1024 | number: '1.0-0' }} KB</td><td>{{ humanize(doc.status) }}</td></tr>
                          }
                        </tbody>
                      </table>
                    }
                  }
                </section>
              }

              @case (6) {
                <section class="card" aria-labelledby="s6">
                  <h2 id="s6">Check your application</h2>
                  @if (draft(); as d) {
                    @if (d.missing.length > 0) {
                      <div class="alert error" role="alert">
                        <strong>Please finish these first</strong>
                        <ul>
                          @for (m of d.missing; track m.message) {
                            <li>{{ m.message }}
                              @if (m.step === 0) { <a routerLink="/account/verify">Verify now</a> } @else { <button class="link" type="button" (click)="goTo(m.step)">Go to step {{ m.step }}</button> }
                            </li>
                          }
                        </ul>
                      </div>
                    }
                    <div class="grid two">
                      <div>
                        <h3>The loan <button class="link" type="button" (click)="goTo(1)">Change</button></h3>
                        <p>R{{ d.amount | number: '1.2-2' }} over {{ d.termMonths }} month{{ d.termMonths === 1 ? '' : 's' }}</p>
                        @if (cost(); as k) { <p class="muted">Total you pay back: R{{ k.totalRepayable | number: '1.2-2' }} (cost of the loan R{{ k.totalCostOfCredit | number: '1.2-2' }})</p> }
                        <h3>About you <button class="link" type="button" (click)="goTo(2)">Change</button></h3>
                        <p>{{ d.personal.addressLine1 }}, {{ d.personal.city }} {{ d.personal.postalCode }}<br />{{ humanize(d.personal.employment) }} {{ d.personal.employerName ? '(' + d.personal.employerName + ')' : '' }}</p>
                      </div>
                      <div>
                        <h3>Your money <button class="link" type="button" (click)="goTo(3)">Change</button></h3>
                        <p>Income R{{ d.finances.grossMonthlyIncome | number: '1.2-2' }} &middot; deductions R{{ d.finances.statutoryDeductions | number: '1.2-2' }} &middot;
                          living costs R{{ d.finances.declaredExpenses | number: '1.2-2' }} &middot; other debts R{{ (d.finances.declaredObligations ?? 0) | number: '1.2-2' }}</p>
                        <h3>Your answers <button class="link" type="button" (click)="goTo(4)">Change</button></h3>
                        <p>Court order: {{ yesNo(d.declarations.courtOrder) }}. Debt review: {{ yesNo(d.declarations.debtReview) }}.
                          Information true and complete: {{ d.declarations.truthConfirmed ? 'confirmed' : 'not yet' }}
                          @if (d.declarations.at) { <span class="muted">({{ d.declarations.at | date: 'medium' }}, wording {{ d.declarations.version }})</span> }</p>
                        <h3>Documents <button class="link" type="button" (click)="goTo(5)">Change</button></h3>
                        <p>{{ d.documents.length }} file{{ d.documents.length === 1 ? '' : 's' }} uploaded</p>
                      </div>
                    </div>
                    <p class="muted">When you send this, we check it right away. Sending it does not mean you have a loan. You will see the result on the next page.</p>
                    <div class="actions">
                      <button class="btn primary" type="button" [disabled]="busy() || d.missing.length > 0" (click)="submit()">Send my application</button>
                    </div>
                  }
                </section>
              }
            }
          </form>

          <div class="actions nav">
            @if (step() > 1) { <button class="btn" type="button" [disabled]="busy()" (click)="back()">Back</button> }
            @if (step() < 6) {
              <button class="btn primary" type="button" [disabled]="busy() || (step() === 1 && !!limitError())" (click)="next()">
                {{ step() === 5 ? 'Continue to review' : 'Save and continue' }}
              </button>
            }
            @if (draft(); as d) { <span class="muted">Saved {{ d.lastSavedAt | date: 'short' }}</span> }
          </div>
        }
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `
    .steps { list-style: none; display: flex; flex-wrap: wrap; gap: 6px 14px; padding: 0; margin: 0 0 16px; }
    .steps li { color: var(--muted); display: flex; gap: 6px; align-items: center; }
    .steps li.current { color: var(--primary); font-weight: 700; }
    .steps li.done { color: var(--good); }
    .steps .n { display: inline-grid; place-items: center; width: 26px; height: 26px; border-radius: 50%; border: 2px solid currentColor; font-size: 13px; }
    .help { margin: 0 0 12px; } .help summary { cursor: pointer; color: var(--primary); min-height: 32px; }
    .error-text { color: var(--bad); font-weight: 600; min-height: 1.4em; }
    .cost { margin-top: 12px; background: #f8faff; border: 1px solid var(--border); border-radius: 8px; padding: 6px 14px 10px; }
    .link { background: none; border: none; color: var(--primary); cursor: pointer; font: inherit; text-decoration: underline; min-height: 32px; }
    input[type='number'], input, select, textarea { min-height: 44px; }
    .question label.option { min-height: 44px; align-items: center; }
    input[type='checkbox'], input[type='radio'] { width: 22px; height: 22px; }
    .actions.nav { align-items: center; }
  `,
})
export class Apply implements OnInit, OnDestroy {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly steps = STEPS;
  protected readonly humanize = humanize;
  protected readonly config = signal<JourneyConfig | null>(null);
  protected readonly draft = signal<Draft | null>(null);
  protected readonly cost = signal<CostSummary | null>(null);
  protected readonly step = signal(1);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly offline = signal(false);
  protected readonly limitError = signal<string | null>(null);

  protected readonly form = new FormGroup({
    amount: new FormControl<number | null>(null),
    term: new FormControl<number | null>(null),
    purpose: new FormControl<string>('', { nonNullable: true }),
    employment: new FormControl<'Employed' | 'SelfEmployed' | 'Unemployed' | 'Other'>('Employed', { nonNullable: true }),
    employerName: new FormControl<string>('', { nonNullable: true }),
    addressLine1: new FormControl<string>('', { nonNullable: true }),
    addressLine2: new FormControl<string>('', { nonNullable: true }),
    city: new FormControl<string>('', { nonNullable: true }),
    postalCode: new FormControl<string>('', { nonNullable: true }),
    incomeType: new FormControl<'Salaried' | 'NonSalaried' | 'SelfEmployed'>('Salaried', { nonNullable: true }),
    grossMonthlyIncome: new FormControl<number | null>(null),
    statutoryDeductions: new FormControl<number | null>(null),
    declaredExpenses: new FormControl<number | null>(null),
    declaredObligations: new FormControl<number | null>(null),
    payPeriods: new FormControl<string>('', { nonNullable: true }),
    householdShared: new FormControl<boolean>(false, { nonNullable: true }),
    businessPurpose: new FormControl<boolean>(false, { nonNullable: true }),
    businessRevenueEstimate: new FormControl<number | null>(null),
    businessBasis: new FormControl<string>('', { nonNullable: true }),
    // Every legal answer starts empty.
    courtOrder: new FormControl<boolean | null>(null),
    debtReview: new FormControl<boolean | null>(null),
    adult: new FormControl<boolean>(false, { nonNullable: true }),
    truth: new FormControl<boolean>(false, { nonNullable: true }),
  });

  private submissionKey = newSubmissionKey();
  private subscriptions = new Subscription();
  private retry: (() => void) | null = null;
  private readonly onOnline = () => {
    this.offline.set(false);
    this.retry?.();
  };

  ngOnInit(): void {
    window.addEventListener('online', this.onOnline);
    this.api.getJson<JourneyConfig>('journey/config').subscribe({
      next: (c) => { this.config.set(c); this.load(c); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });

    this.subscriptions.add(this.form.controls.amount.valueChanges.pipe(debounceTime(350)).subscribe(() => this.refreshCost()));
    this.subscriptions.add(this.form.controls.term.valueChanges.pipe(debounceTime(350)).subscribe(() => this.refreshCost()));
    this.subscriptions.add(this.form.valueChanges.pipe(debounceTime(300)).subscribe(() => this.keepOnDevice()));
  }

  ngOnDestroy(): void {
    window.removeEventListener('online', this.onOnline);
    this.subscriptions.unsubscribe();
  }

  protected stepName(): string {
    return STEPS[this.step() - 1];
  }

  protected bad(name: string): 'true' | null {
    if (!this.touchedSteps.has(this.step())) return null;
    const value = (this.form.controls as Record<string, FormControl>)[name].value as unknown;
    if (name === 'postalCode') return /^\d{4}$/.test(String(value ?? '').trim()) ? null : 'true';
    if (name === 'grossMonthlyIncome') return typeof value === 'number' && value > 0 ? null : 'true';
    return String(value ?? '').trim() ? null : 'true';
  }

  private readonly touchedSteps = new Set<number>();

  protected yesNo(value: boolean | null): string {
    return value === null ? 'not answered' : value ? 'yes' : 'no';
  }

  // ---- Loading and resuming ----

  private load(c: JourneyConfig): void {
    this.api.getJson<Draft | null>('journey/applications/current').subscribe({
      next: (d) => {
        if (d) {
          this.adopt(d);
          this.restoreFromDevice(d);
          this.step.set(Math.min(6, Math.max(1, d.lastStep >= 5 ? 6 : d.lastStep + 1)));
          this.notice.set(`We found your saved application ${d.applicationNumber}. You can carry on where you stopped.`);
        } else {
          const local = loadLocalDraft(localStorage, this.auth.username() ?? '');
          if (local) { this.form.patchValue(local.values as never, { emitEvent: false }); this.submissionKey = local.submissionKey; this.notice.set('We restored what you typed on this device.'); }
          else this.form.patchValue({ amount: Math.min(2000, c.maxAmount), term: Math.min(3, c.maxTermMonths) }, { emitEvent: false });
        }
        this.refreshCost();
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private adopt(d: Draft): void {
    this.draft.set(d);
    this.form.patchValue({
      amount: d.amount, term: d.termMonths, purpose: d.purpose ?? '',
      employment: d.personal.employment, employerName: d.personal.employerName ?? '', addressLine1: d.personal.addressLine1, addressLine2: d.personal.addressLine2 ?? '',
      city: d.personal.city, postalCode: d.personal.postalCode,
      incomeType: d.finances.incomeType, grossMonthlyIncome: d.finances.grossMonthlyIncome || null, statutoryDeductions: d.finances.statutoryDeductions,
      declaredExpenses: d.finances.declaredExpenses, declaredObligations: d.finances.declaredObligations, payPeriods: (d.finances.payPeriodIncomes ?? []).join(', '),
      householdShared: d.finances.householdShared, businessPurpose: d.finances.businessPurpose, businessRevenueEstimate: d.finances.businessRevenueEstimate,
      businessBasis: d.finances.businessBasis ?? '',
      courtOrder: d.declarations.courtOrder, debtReview: d.declarations.debtReview, adult: d.declarations.adult === true, truth: d.declarations.truthConfirmed,
    }, { emitEvent: false });
  }

  // What was typed on this device after the last save to the server wins, so a dropped connection loses nothing.
  private restoreFromDevice(d: Draft): void {
    const local = loadLocalDraft(localStorage, this.auth.username() ?? '');
    if (!local || (local.applicationId !== null && local.applicationId !== d.id)) return;
    const saved = d.lastSavedAt ? Date.parse(d.lastSavedAt) : 0;
    if (local.savedAt > saved) {
      this.form.patchValue(local.values as never, { emitEvent: false });
      this.submissionKey = local.submissionKey;
    }
  }

  private keepOnDevice(): void {
    saveLocalDraft(localStorage, {
      user: this.auth.username() ?? '', applicationId: this.draft()?.id ?? null, savedAt: Date.now(), values: this.form.getRawValue(), submissionKey: this.submissionKey,
    });
  }

  // ---- Step 1 cost summary ----

  private refreshCost(): void {
    const c = this.config();
    if (!c) return;
    const { amount, term } = this.form.getRawValue();
    const error = amountTermError(amount, term, c);
    this.limitError.set(error);
    if (error) { this.cost.set(null); return; }
    this.api.getJson<CostSummary>('journey/cost', { amount: amount!, termMonths: term! }).subscribe({
      next: (k) => this.cost.set(k),
      error: (e: unknown) => { this.cost.set(null); this.limitError.set(apiError(e)); },
    });
  }

  // ---- Saving a step ----

  protected back(): void {
    this.error.set(null);
    this.step.update((s) => Math.max(1, s - 1));
  }

  protected goTo(step: number): void {
    this.error.set(null);
    this.step.set(step);
  }

  protected next(): void {
    this.error.set(null);
    this.notice.set(null);
    this.touchedSteps.add(this.step());
    const v = this.form.getRawValue();
    const step = this.step();

    let call: Observable<Draft> | null = null;
    if (step === 1) {
      const message = amountTermError(v.amount, v.term, this.config()!);
      if (message) { this.limitError.set(message); return; }
      const body = { amount: v.amount, termMonths: v.term, purpose: v.purpose || null };
      const id = this.draft()?.id;
      call = id ? this.api.putJson<Draft>(`journey/applications/${id}/steps/amount`, body) : this.api.postJson<Draft>('journey/applications', body);
    } else if (step === 5) {
      this.step.set(6);
      this.refreshDraft();
      return;
    } else {
      const id = this.draft()?.id;
      if (!id) { this.step.set(1); return; }
      if (step === 2) {
        if (!v.addressLine1.trim() || !v.city.trim() || !/^\d{4}$/.test(v.postalCode.trim())) { this.error.set('Please fill in your address and a four digit postal code.'); return; }
        call = this.api.putJson<Draft>(`journey/applications/${id}/steps/personal`, {
          employment: v.employment, employerName: v.employerName || null, addressLine1: v.addressLine1, addressLine2: v.addressLine2 || null, city: v.city, postalCode: v.postalCode,
        });
      } else if (step === 3) {
        if (!v.grossMonthlyIncome || v.grossMonthlyIncome <= 0) { this.error.set('Please enter your income each month before tax.'); return; }
        const periods = v.payPeriods.split(',').map((p) => p.trim()).filter(Boolean).map(Number);
        if (periods.some((p) => Number.isNaN(p))) { this.error.set('The monthly amounts must be numbers separated by commas.'); return; }
        call = this.api.putJson<Draft>(`journey/applications/${id}/steps/finances`, {
          incomeType: v.incomeType, grossMonthlyIncome: v.grossMonthlyIncome, payPeriodIncomes: periods.length ? periods : null,
          statutoryDeductions: v.statutoryDeductions ?? 0, declaredExpenses: v.declaredExpenses ?? 0, declaredObligations: v.declaredObligations ?? 0,
          householdShared: v.householdShared, businessPurpose: v.businessPurpose, businessRevenueEstimate: v.businessPurpose ? v.businessRevenueEstimate : null,
          businessBasis: v.businessPurpose ? v.businessBasis || null : null,
        });
      } else if (step === 4) {
        if (v.courtOrder === null || v.debtReview === null) { this.error.set('Please answer both questions with yes or no.'); return; }
        if (!v.adult) { this.error.set('You need to confirm that you are 18 or older and able to make decisions about your own money.'); return; }
        if (!v.truth) { this.error.set('Please confirm that what you told us is true and complete.'); return; }
        call = this.api.putJson<Draft>(`journey/applications/${id}/steps/declarations`, { adult: v.adult, courtOrder: v.courtOrder, debtReview: v.debtReview, truthConfirmed: v.truth });
      }
    }
    if (call) this.run(call, (d) => { this.adopt(d); this.step.set(step + 1); this.keepOnDevice(); if (step === 1) this.refreshCost(); }, () => this.next());
  }

  private refreshDraft(): void {
    const id = this.draft()?.id;
    if (!id) return;
    this.api.getJson<Draft>(`journey/applications/${id}/draft`).subscribe({ next: (d) => this.draft.set(d), error: (e: unknown) => this.error.set(apiError(e)) });
  }

  // A dropped connection keeps the typed values on this device and tries again when the browser is back online.
  private run<T>(call: Observable<T>, done: (value: T) => void, retry: () => void): void {
    this.busy.set(true);
    call.subscribe({
      next: (value) => { this.busy.set(false); this.offline.set(false); this.retry = null; done(value); },
      error: (e: unknown) => {
        this.busy.set(false);
        if (e instanceof Object && 'status' in e && (e as { status: number }).status === 0) { this.offline.set(true); this.retry = retry; this.keepOnDevice(); }
        else this.error.set(apiError(e));
      },
    });
  }

  // ---- Step 5: evidence ----

  protected upload(type: string, input: HTMLInputElement): void {
    this.error.set(null);
    const id = this.draft()?.id;
    const file = input.files?.[0];
    if (!id || !file) { this.error.set('Choose a file first.'); return; }
    const max = this.config()?.maxUploadBytes ?? 5 * 1024 * 1024;
    if (file.size > max) { this.error.set(`That file is larger than ${Math.round(max / 1048576)} MB. Please send a smaller file.`); return; }
    if (!UPLOAD_TYPES.includes(file.type)) { this.error.set('We can only accept PDF, PNG or JPEG files.'); return; }

    const body = new FormData();
    body.append('type', type);
    body.append('file', file, file.name);
    this.run(this.api.upload<unknown>(`journey/applications/${id}/documents`, body), () => { input.value = ''; this.notice.set('Your file was uploaded.'); this.refreshDraft(); }, () => this.upload(type, input));
  }

  // ---- Step 6: send ----

  protected submit(): void {
    const id = this.draft()?.id;
    if (!id) return;
    this.error.set(null);
    this.run(this.api.postJson<{ id: number }>(`journey/applications/${id}/submit`, { idempotencyKey: this.submissionKey }), () => {
      clearLocalDraft(localStorage);
      void this.router.navigate(['/applications', id], { state: { justSent: true } });
    }, () => this.submit());
  }
}
