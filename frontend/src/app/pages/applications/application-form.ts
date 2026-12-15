import { DecimalPipe } from '@angular/common';
import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { forkJoin, startWith } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { blankToNull, humanize, monthlyPayment, round2 } from '../../core/format';
import {
  Customer, INCOME_TYPES, IncomeType, LoanApplication, LoanApplicationRequest, LoanProduct, REPLACEMENT_KINDS, ReplacementKind, Settlement,
} from '../../core/models';

type YesNo = '' | 'yes' | 'no';

const toYesNo = (value: boolean | null): YesNo => (value === null ? '' : value ? 'yes' : 'no');
const fromYesNo = (value: YesNo): boolean | null => (value === '' ? null : value === 'yes');

@Component({
  selector: 'app-application-form',
  imports: [ReactiveFormsModule, RouterLink, DecimalPipe],
  template: `
    <div class="page">
      <div class="page-header"><h1>{{ id() ? 'Edit application' : 'New application' }}</h1></div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (profileMissing()) {
        <div class="alert info">You need a profile before you can apply. <a routerLink="/customers/new">Create my profile</a></div>
      }

      <form [formGroup]="form" (ngSubmit)="save()">
        @if (settlement(); as s) {
          <div class="alert info">
            This application replaces loan {{ s.loanNumber }}. It pays off about <strong>R{{ s.value | number: '1.2-2' }}</strong> still owed, and the new loan is
            assessed again from the start. No initiation fee is charged on a replacement loan. The new amount must be more than what is owed.
            <div class="field mt">
              <label for="kind">What are you doing?</label>
              <select id="kind" formControlName="replacementKind">
                @for (k of kinds; track k) { <option [value]="k">{{ label(k) }}</option> }
              </select>
            </div>
          </div>
        }
        <div class="card">
          <h2>The loan</h2>
          <div class="form-grid">
            <div class="field">
              <label for="customer">Customer</label>
              <select id="customer" formControlName="customerId">
                <option [ngValue]="0">Select a customer…</option>
                @for (c of customers(); track c.id) { <option [ngValue]="c.id">{{ c.firstName }} {{ c.lastName }} ({{ c.nationalIdNumber }})</option> }
              </select>
            </div>
            <div class="field">
              <label for="product">Loan product</label>
              <select id="product" formControlName="loanProductId">
                <option [ngValue]="0">Select a product…</option>
                @for (p of selectableProducts(); track p.id) { <option [ngValue]="p.id">{{ p.name }}</option> }
              </select>
            </div>
            <div class="field">
              <label for="amount">Amount you want to borrow (R)</label>
              <input id="amount" type="number" step="0.01" formControlName="requestedAmount" />
              @if (product(); as p) { <span class="hint">{{ p.minAmount | number: '1.0-0' }} – {{ p.maxAmount | number: '1.0-0' }}</span> }
            </div>
            <div class="field">
              <label for="term">Number of monthly payments</label>
              <input id="term" type="number" formControlName="termMonths" />
              @if (product(); as p) { <span class="hint">{{ p.minTermMonths }} – {{ p.maxTermMonths }} months</span> }
            </div>
            <div class="field wide"><label for="purpose">What is the loan for?</label><input id="purpose" formControlName="purpose" /></div>
          </div>

          @if (product(); as p) {
            @if (estimate(); as e) {
              <div class="alert info mt">
                Rough estimate for a first loan this year: about <strong>R{{ e.monthly | number: '1.2-2' }}</strong> a month
                (interest at {{ p.firstLoanMonthlyRatePercent | number: '1.0-2' }}% a month, a R{{ p.monthlyServiceFee | number: '1.2-2' }} service fee and a one-off
                initiation fee of about R{{ e.initiation | number: '1.2-2' }} spread over the payments).
                You will see the exact cost in your quotation before you decide.
              </div>
            }
          }
        </div>

        <div class="card mt">
          <h2>Your income and expenses</h2>
          <p class="muted">We must check that you can afford the loan. Please give your gross (before tax) amounts per month.</p>
          <div class="form-grid">
            <div class="field">
              <label for="incomeType">How do you earn your income?</label>
              <select id="incomeType" formControlName="incomeType">
                @for (t of incomeTypes; track t) { <option [value]="t">{{ label(t) }}</option> }
              </select>
            </div>
            <div class="field"><label for="gross">Gross monthly income (R)</label><input id="gross" type="number" step="0.01" formControlName="grossMonthlyIncome" /></div>
            <div class="field">
              <label for="periods">Income each pay period, if it changes a lot (optional)</label>
              <input id="periods" formControlName="payPeriodIncomes" placeholder="For example: 8000, 10000, 12000" />
              <span class="hint">Give at least three pay periods. We use the average.</span>
            </div>
            <div class="field"><label for="deductions">Tax and other statutory deductions (R)</label><input id="deductions" type="number" step="0.01" formControlName="statutoryDeductions" /></div>
            <div class="field">
              <label for="expenses">Monthly living expenses (R)</label>
              <input id="expenses" type="number" step="0.01" formControlName="declaredExpenses" />
              <span class="hint">Rent, food, transport, school fees and so on. We use at least the legal minimum for your income.</span>
            </div>
            <div class="field">
              <label for="obligations">Monthly payments on your other debts (R)</label>
              <input id="obligations" type="number" step="0.01" formControlName="declaredObligations" />
              <span class="hint">Enter 0 if you have none. Leave empty only if you do not know.</span>
            </div>
            <div class="field check"><input id="household" type="checkbox" formControlName="householdShared" /><label for="household">I share household income and expenses with other people</label></div>
            <div class="field check"><input id="business" type="checkbox" formControlName="businessPurpose" /><label for="business">The loan is for a business</label></div>
            @if (values().businessPurpose) {
              <div class="field"><label for="revenue">Expected extra monthly revenue (R)</label><input id="revenue" type="number" step="0.01" formControlName="businessRevenueEstimate" /></div>
              <div class="field wide"><label for="basis">Why do you expect the business to succeed?</label><input id="basis" formControlName="businessBasis" /></div>
            }
          </div>
        </div>

        <div class="card mt">
          <h2>Declarations</h2>
          <div class="form-grid">
            <div class="field wide">
              <label for="court">Are you under a court order that declares you mentally unfit, or under an administration order?</label>
              <select id="court" formControlName="declaredCourtOrder">
                <option value="">Choose…</option><option value="no">No</option><option value="yes">Yes</option>
              </select>
            </div>
            <div class="field wide">
              <label for="review">Are you under debt review, or have you applied for debt review?</label>
              <select id="review" formControlName="declaredDebtReview">
                <option value="">Choose…</option><option value="no">No</option><option value="yes">Yes</option>
              </select>
            </div>
            <div class="field wide check">
              <input id="truth" type="checkbox" formControlName="truthConfirmed" />
              <label for="truth">I confirm that everything I have told you is true and complete. I understand that you rely on it to decide whether to lend to me.</label>
            </div>
          </div>
        </div>

        <div class="actions">
          <button class="btn primary" type="submit" [disabled]="busy()">Save as draft</button>
          <a class="btn" [routerLink]="id() ? ['/applications', id()] : ['/applications']">Cancel</a>
        </div>
      </form>
    </div>
  `,
})
export class ApplicationForm implements OnInit {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthService);

  readonly id = input<string>();
  readonly customerId = input<string>();
  readonly replacesLoanId = input<string>();

  protected readonly kinds = REPLACEMENT_KINDS;
  protected readonly settlement = signal<Settlement | null>(null);

  protected readonly incomeTypes = INCOME_TYPES;
  protected readonly customers = signal<Customer[]>([]);
  protected readonly products = signal<LoanProduct[]>([]);
  protected readonly profileMissing = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    customerId: [0, [Validators.required, Validators.min(1)]],
    loanProductId: [0, [Validators.required, Validators.min(1)]],
    requestedAmount: [0, [Validators.required, Validators.min(0.01)]],
    termMonths: [3, [Validators.required, Validators.min(1)]],
    purpose: [''],
    incomeType: ['Salaried' as IncomeType],
    grossMonthlyIncome: [0, [Validators.required, Validators.min(0)]],
    payPeriodIncomes: [''],
    statutoryDeductions: [0, [Validators.required, Validators.min(0)]],
    declaredExpenses: [0, [Validators.required, Validators.min(0)]],
    declaredObligations: [null as number | null],
    householdShared: [false],
    businessPurpose: [false],
    businessRevenueEstimate: [null as number | null],
    businessBasis: [''],
    declaredCourtOrder: ['' as YesNo],
    declaredDebtReview: ['' as YesNo],
    truthConfirmed: [false],
    replacementKind: ['TopUp' as ReplacementKind],
  });

  protected readonly values = toSignal(this.form.valueChanges.pipe(startWith(this.form.getRawValue())), {
    initialValue: this.form.getRawValue(),
  });

  protected readonly product = computed(() => this.products().find((p) => p.id === this.values().loanProductId) ?? null);
  protected readonly selectableProducts = computed(() =>
    this.products().filter((p) => p.isActive || p.id === this.values().loanProductId),
  );

  // A rough guide only: the quotation, built from the legal parameters on the server, is the exact figure.
  protected readonly estimate = computed(() => {
    const p = this.product();
    const v = this.values();
    const amount = v.requestedAmount ?? 0;
    const term = v.termMonths ?? 0;
    if (!p || amount <= 0 || term <= 0) return null;

    const initiation = round2(Math.min(165 + 0.1 * Math.max(0, amount - 1000), 1050, 0.15 * amount));
    const monthly = monthlyPayment(amount, p.firstLoanMonthlyRatePercent * 12, term) + p.monthlyServiceFee + initiation / term;
    return { monthly: round2(monthly), initiation };
  });

  protected label(value: string): string {
    return humanize(value);
  }

  ngOnInit(): void {
    const id = this.id();
    forkJoin({ customers: this.api.customers(), products: this.api.products() }).subscribe({
      next: ({ customers, products }) => {
        this.customers.set(customers);
        this.products.set(products);
        this.profileMissing.set(!this.auth.isAdmin() && customers.length === 0);

        if (id) {
          this.form.controls.customerId.disable();
          this.api.application(+id).subscribe({
            next: (a) => {
              this.patch(a);
              this.loadReplacement(a);
            },
            error: (e: unknown) => this.error.set(apiError(e)),
          });
        } else if (!this.auth.isAdmin()) {
          // An Applicant always applies as themselves.
          const own = customers[0];
          if (own) {
            this.form.patchValue({ customerId: own.id });
            this.form.controls.customerId.disable();
          }
        } else if (this.customerId()) {
          this.form.patchValue({ customerId: +this.customerId()! });
        }
        this.loadReplacement();
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  // A top up or refinance: the loan being replaced is shown with what it costs to settle.
  private loadReplacement(app?: LoanApplication): void {
    const loanId = app?.replacesLoanId ?? (this.replacesLoanId() ? +this.replacesLoanId()! : null);
    if (!loanId) return;
    this.api.settlement(loanId).subscribe({
      next: (s) => {
        this.settlement.set(s);
        if (!this.form.value.requestedAmount) this.form.patchValue({ requestedAmount: Math.ceil(s.value + 500) });
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
    if (app?.replacementKind) this.form.patchValue({ replacementKind: app.replacementKind });
  }

  private patch(a: LoanApplication): void {
    this.form.patchValue({
      customerId: a.customerId,
      loanProductId: a.loanProductId,
      requestedAmount: a.requestedAmount,
      termMonths: a.termMonths,
      purpose: a.purpose ?? '',
      incomeType: a.incomeType,
      grossMonthlyIncome: a.grossMonthlyIncome,
      payPeriodIncomes: (a.payPeriodIncomes ?? []).join(', '),
      statutoryDeductions: a.statutoryDeductions,
      declaredExpenses: a.declaredExpenses,
      declaredObligations: a.declaredObligations,
      householdShared: a.householdShared,
      businessPurpose: a.businessPurpose,
      businessRevenueEstimate: a.businessRevenueEstimate,
      businessBasis: a.businessBasis ?? '',
      declaredCourtOrder: toYesNo(a.declaredCourtOrder),
      declaredDebtReview: toYesNo(a.declaredDebtReview),
      truthConfirmed: a.truthConfirmed,
    });
  }

  protected save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Choose a customer and product, and enter an amount, a term and your income and expenses.');
      return;
    }

    const v = this.form.getRawValue();
    const periods = v.payPeriodIncomes
      .split(/[,;\s]+/)
      .filter(Boolean)
      .map(Number);
    if (periods.some((p) => Number.isNaN(p))) {
      this.error.set('Income for each pay period must be numbers separated by commas.');
      return;
    }

    const body: LoanApplicationRequest = {
      customerId: v.customerId,
      loanProductId: v.loanProductId,
      requestedAmount: v.requestedAmount,
      termMonths: v.termMonths,
      purpose: blankToNull(v.purpose),
      incomeType: v.incomeType,
      grossMonthlyIncome: v.grossMonthlyIncome,
      payPeriodIncomes: periods.length ? periods : null,
      statutoryDeductions: v.statutoryDeductions,
      declaredExpenses: v.declaredExpenses,
      declaredObligations: v.declaredObligations,
      householdShared: v.householdShared,
      businessPurpose: v.businessPurpose,
      businessRevenueEstimate: v.businessPurpose ? v.businessRevenueEstimate : null,
      businessBasis: v.businessPurpose ? blankToNull(v.businessBasis) : null,
      declaredCourtOrder: fromYesNo(v.declaredCourtOrder),
      declaredDebtReview: fromYesNo(v.declaredDebtReview),
      truthConfirmed: v.truthConfirmed,
      replacesLoanId: this.settlement()?.loanId ?? null,
      replacementKind: this.settlement() ? v.replacementKind : null,
    };
    const id = this.id();

    this.busy.set(true);
    this.error.set(null);
    (id ? this.api.updateApplication(+id, body) : this.api.createApplication(body)).subscribe({
      next: (a) => void this.router.navigate(['/applications', a.id]),
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.busy.set(false);
      },
    });
  }
}
