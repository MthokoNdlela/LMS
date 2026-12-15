import { DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { blankToNull } from '../../core/format';
import { LoanProduct, LoanProductRequest } from '../../core/models';
import { Badge } from '../../shared/badge';

@Component({
  selector: 'app-product-list',
  imports: [ReactiveFormsModule, DecimalPipe, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Loan products</h1>
        <span class="spacer"></span>
        @if (editing() === null && auth.isAdministrator()) { <button class="btn primary" type="button" (click)="startNew()">New product</button> }
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }

      @if (editing() !== null) {
        <form class="card" [formGroup]="form" (ngSubmit)="save()">
          <h2>{{ editing() === 'new' ? 'New product' : 'Edit product' }}</h2>
          <div class="form-grid">
            <div class="field"><label for="name">Name</label><input id="name" formControlName="name" /></div>
            <div class="field"><label for="description">Description</label><input id="description" formControlName="description" /></div>
            <div class="field">
              <label for="r1">First loan interest (% a month)</label>
              <input id="r1" type="number" step="0.01" formControlName="firstLoanMonthlyRatePercent" />
              <span class="hint">Legal maximum 5% a month on the first short term loan in a calendar year.</span>
            </div>
            <div class="field">
              <label for="r2">Later loan interest (% a month)</label>
              <input id="r2" type="number" step="0.01" formControlName="subsequentLoanMonthlyRatePercent" />
              <span class="hint">Legal maximum 3% a month on later loans in the same calendar year.</span>
            </div>
            <div class="field">
              <label for="service">Monthly service fee</label>
              <input id="service" type="number" step="0.01" formControlName="monthlyServiceFee" />
              <span class="hint">Legal maximum R60 a month. The initiation fee is always calculated by the system.</span>
            </div>
            <div class="field"><label for="minAmount">Minimum amount</label><input id="minAmount" type="number" formControlName="minAmount" /></div>
            <div class="field"><label for="maxAmount">Maximum amount</label><input id="maxAmount" type="number" formControlName="maxAmount" /></div>
            <div class="field"><label for="minTerm">Minimum term (months)</label><input id="minTerm" type="number" formControlName="minTermMonths" /></div>
            <div class="field"><label for="maxTerm">Maximum term (months)</label><input id="maxTerm" type="number" formControlName="maxTermMonths" /></div>
            <div class="field">
              <label for="stress">Stress test (+ % on the instalment)</label>
              <input id="stress" type="number" step="0.01" formControlName="stressMarginPercent" />
              <span class="hint">The instalment is re-tested at this much more.</span>
            </div>
            <div class="field">
              <label for="bmin">Bureau minimum score</label>
              <input id="bmin" type="number" formControlName="bureauMinScore" />
              <span class="hint">Below this the application is declined.</span>
            </div>
            <div class="field">
              <label for="bref">Bureau refer score</label>
              <input id="bref" type="number" formControlName="bureauReferScore" />
              <span class="hint">Below this the application is referred.</span>
            </div>
            <div class="field check"><input id="life" type="checkbox" formControlName="creditLifeOffered" /><label for="life">Offer credit life insurance</label></div>
            <div class="field check"><input id="active" type="checkbox" formControlName="isActive" /><label for="active">Active</label></div>
          </div>
          <p class="muted">
            Every value is checked against the legal limits when you save, and anything above a limit is refused.
            Changes only affect new applications; existing loans keep the terms they were signed with.
          </p>
          <div class="actions">
            <button class="btn primary" type="submit" [disabled]="busy()">Save</button>
            <button class="btn" type="button" (click)="cancel()">Cancel</button>
          </div>
        </form>
      }

      <div class="card table-wrap">
        @if (products().length === 0) {
          <div class="empty">{{ loading() ? 'Loading…' : 'No products yet.' }}</div>
        } @else {
          <table class="table">
            <thead>
              <tr>
                <th>Name</th><th class="num">Interest (a month)</th><th class="num">Amount</th><th class="num">Term</th>
                <th class="num">Service fee</th><th>Insurance</th><th>Affordability policy</th><th>Status</th><th></th>
              </tr>
            </thead>
            <tbody>
              @for (p of products(); track p.id) {
                <tr>
                  <td>{{ p.name }}<div class="muted">{{ p.description }}</div></td>
                  <td class="num nowrap">
                    <div>{{ p.firstLoanMonthlyRatePercent | number: '1.0-2' }}% first</div>
                    <div>{{ p.subsequentLoanMonthlyRatePercent | number: '1.0-2' }}% later</div>
                  </td>
                  <td class="num nowrap">{{ p.minAmount | number: '1.0-0' }} – {{ p.maxAmount | number: '1.0-0' }}</td>
                  <td class="num nowrap">{{ p.minTermMonths }} – {{ p.maxTermMonths }} m</td>
                  <td class="num">{{ p.monthlyServiceFee | number: '1.2-2' }}</td>
                  <td>{{ p.creditLifeOffered ? 'Credit life offered' : 'None' }}</td>
                  <td class="nowrap">
                    <div>Stress +{{ p.stressMarginPercent | number: '1.0-2' }}%</div>
                    <div>Bureau {{ p.bureauMinScore }} / {{ p.bureauReferScore }}</div>
                  </td>
                  <td><app-badge [value]="p.isActive ? 'Active' : 'Inactive'" /></td>
                  <td class="right nowrap">
                    @if (auth.isAdministrator()) {
                      <button class="btn sm" type="button" (click)="startEdit(p)">Edit</button>
                      <button class="btn sm danger" type="button" (click)="remove(p)">Delete</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </div>
  `,
})
export class ProductList implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly products = signal<LoanProduct[]>([]);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly editing = signal<number | 'new' | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    name: ['', Validators.required],
    description: [''],
    firstLoanMonthlyRatePercent: [5, [Validators.required, Validators.min(0), Validators.max(100)]],
    subsequentLoanMonthlyRatePercent: [3, [Validators.required, Validators.min(0), Validators.max(100)]],
    monthlyServiceFee: [60, [Validators.required, Validators.min(0)]],
    creditLifeOffered: [false],
    minAmount: [500, [Validators.required, Validators.min(0.01)]],
    maxAmount: [8000, [Validators.required, Validators.min(0.01)]],
    minTermMonths: [1, [Validators.required, Validators.min(1)]],
    maxTermMonths: [6, [Validators.required, Validators.min(1)]],
    stressMarginPercent: [10, [Validators.required, Validators.min(0), Validators.max(100)]],
    bureauMinScore: [600, [Validators.required, Validators.min(300), Validators.max(850)]],
    bureauReferScore: [650, [Validators.required, Validators.min(300), Validators.max(850)]],
    isActive: [true],
  });

  ngOnInit(): void {
    this.load();
  }

  protected startNew(): void {
    this.form.reset();
    this.error.set(null);
    this.editing.set('new');
  }

  protected startEdit(product: LoanProduct): void {
    this.form.reset({ ...product, description: product.description ?? '' });
    this.error.set(null);
    this.editing.set(product.id);
  }

  protected cancel(): void {
    this.editing.set(null);
  }

  protected save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Please complete all required fields with valid values.');
      return;
    }

    const value = this.form.getRawValue();
    const body: LoanProductRequest = { ...value, description: blankToNull(value.description) };
    const editing = this.editing();

    this.busy.set(true);
    this.error.set(null);
    (editing === 'new' || editing === null ? this.api.createProduct(body) : this.api.updateProduct(editing, body)).subscribe({
      next: () => {
        this.busy.set(false);
        this.editing.set(null);
        this.load();
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }

  protected remove(product: LoanProduct): void {
    if (!confirm(`Delete ${product.name}?`)) return;
    this.error.set(null);
    this.api.deleteProduct(product.id).subscribe({
      next: () => this.load(),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private load(): void {
    this.api.products().subscribe({
      next: (products) => {
        this.products.set(products);
        this.loading.set(false);
      },
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.loading.set(false);
      },
    });
  }
}
