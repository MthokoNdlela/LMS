import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { blankToNull, humanize, today } from '../../core/format';
import {
  BusinessDayAdd, BusinessDayCount, Holiday, OBLIGATION_FREQUENCIES, OBLIGATION_STATUSES, Obligation, ObligationRequest,
} from '../../core/models';
import { Badge } from '../../shared/badge';

@Component({
  selector: 'app-calendar',
  imports: [ReactiveFormsModule, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Compliance calendar</h1>
        <span class="sub">Regulatory duties with owners and due dates, plus the shared business day calculator.</span>
        <span class="spacer"></span>
        @if (auth.canManageCompliance() && editing() === null) {
          <button class="btn primary" type="button" (click)="startNew()">New obligation</button>
        }
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }

      @if (editing() !== null) {
        <form class="card" [formGroup]="form" (ngSubmit)="save()">
          <h2>{{ editing() === 'new' ? 'New obligation' : 'Edit obligation' }}</h2>
          <div class="form-grid">
            <div class="field"><label for="name">Name</label><input id="name" formControlName="name" /></div>
            <div class="field"><label for="source">Legal source</label><input id="source" formControlName="legalSource" /></div>
            <div class="field">
              <label for="frequency">Frequency</label>
              <select id="frequency" formControlName="frequency">
                @for (f of frequencies; track f) { <option [value]="f">{{ label(f) }}</option> }
              </select>
            </div>
            <div class="field">
              <label for="status">Status</label>
              <select id="status" formControlName="status">
                @for (s of statuses; track s) { <option [value]="s">{{ label(s) }}</option> }
              </select>
            </div>
            <div class="field"><label for="due">Next due date</label><input id="due" type="date" formControlName="nextDueDate" /></div>
            <div class="field"><label for="owner">Owner</label><input id="owner" formControlName="owner" /></div>
            <div class="field"><label for="reminder">Remind (days before)</label><input id="reminder" type="number" formControlName="reminderDaysBefore" /></div>
            <div class="field"><label for="submitted">Last submitted on</label><input id="submitted" type="date" formControlName="lastSubmittedOn" /></div>
            <div class="field wide"><label for="rule">Due date rule</label><input id="rule" formControlName="dueDateRule" /></div>
            <div class="field wide"><label for="evidence">Evidence (reference or link)</label><input id="evidence" formControlName="evidenceReference" /></div>
            <div class="field wide"><label for="notes">Notes</label><input id="notes" formControlName="notes" /></div>
          </div>
          <div class="actions">
            <button class="btn primary" type="submit" [disabled]="busy()">Save</button>
            <button class="btn" type="button" (click)="editing.set(null)">Cancel</button>
          </div>
        </form>
      }

      <div class="card table-wrap">
        @if (obligations().length === 0) {
          <div class="empty">{{ loading() ? 'Loading…' : 'No obligations yet.' }}</div>
        } @else {
          <table class="table">
            <thead><tr><th>Obligation</th><th>Frequency</th><th>Next due</th><th>Owner</th><th>Status</th><th></th></tr></thead>
            <tbody>
              @for (o of obligations(); track o.id) {
                <tr [class.overdue]="o.isOverdue">
                  <td>{{ o.name }}<div class="muted">{{ o.legalSource }}</div><div class="muted">{{ o.dueDateRule }}</div></td>
                  <td>{{ label(o.frequency) }}</td>
                  <td class="nowrap">
                    {{ o.nextDueDate ?? '—' }}
                    @if (o.isOverdue) { <div><span class="badge bad">Overdue {{ -(o.daysUntilDue ?? 0) }}d</span></div> }
                    @else if (o.reminderDue) { <div><span class="badge warn">Due in {{ o.daysUntilDue }}d</span></div> }
                  </td>
                  <td>{{ o.owner ?? '—' }}</td>
                  <td><app-badge [value]="o.status" /></td>
                  <td class="right">
                    @if (auth.canManageCompliance()) {
                      <button class="btn sm" type="button" (click)="startEdit(o)">Edit</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>

      <div class="card mt">
        <h2>Business day calculator</h2>
        <p class="muted">The same rule is used by every deadline in the system: the first day is not counted, the last day is, and weekends and public holidays are skipped.</p>
        <div class="form-grid">
          <form [formGroup]="addForm" (ngSubmit)="addDays()" class="row">
            <input type="date" formControlName="from" aria-label="Start date" />
            <input type="number" formControlName="days" aria-label="Business days" style="width: 90px" />
            <button class="btn" type="submit">Add business days</button>
            @if (addResult(); as r) { <strong>{{ r.result }}</strong> }
          </form>
          <form [formGroup]="countForm" (ngSubmit)="countDays()" class="row">
            <input type="date" formControlName="from" aria-label="From date" />
            <input type="date" formControlName="to" aria-label="To date" />
            <button class="btn" type="submit">Count business days</button>
            @if (countResult(); as r) { <strong>{{ r.businessDays }}</strong> }
          </form>
        </div>
      </div>

      <div class="card mt">
        <div class="row">
          <h2>Public holidays</h2>
          <span class="spacer"></span>
          <button class="btn sm" type="button" (click)="loadHolidays(year() - 1)">‹</button>
          <strong>{{ year() }}</strong>
          <button class="btn sm" type="button" (click)="loadHolidays(year() + 1)">›</button>
        </div>
        <table class="table">
          <tbody>
            @for (h of holidays(); track h.date) {
              <tr>
                <td class="nowrap">{{ h.date }}</td>
                <td class="nowrap muted">{{ weekday(h.date) }}</td>
                <td>{{ h.name }} @if (h.isAdHoc) { <span class="badge">Added</span> }</td>
                <td class="right">
                  @if (h.isAdHoc && h.id !== null && auth.canManageCompliance()) {
                    <button class="btn sm danger" type="button" (click)="removeHoliday(h.id)">Remove</button>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
        @if (auth.canManageCompliance()) {
          <form class="row mt" [formGroup]="holidayForm" (ngSubmit)="addHoliday()">
            <input type="date" formControlName="date" aria-label="Date" />
            <input class="grow" formControlName="name" placeholder="Name, for example a day declared by the President" />
            <button class="btn" type="submit">Add holiday</button>
          </form>
        }
      </div>
    </div>
  `,
})
export class CalendarPage implements OnInit {
  private readonly api = inject(Api);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly auth = inject(AuthService);

  protected readonly frequencies = OBLIGATION_FREQUENCIES;
  protected readonly statuses = OBLIGATION_STATUSES;
  protected readonly obligations = signal<Obligation[]>([]);
  protected readonly holidays = signal<Holiday[]>([]);
  protected readonly year = signal(new Date().getFullYear());
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly editing = signal<number | 'new' | null>(null);
  protected readonly addResult = signal<BusinessDayAdd | null>(null);
  protected readonly countResult = signal<BusinessDayCount | null>(null);

  protected readonly form = this.fb.group({
    name: ['', Validators.required],
    legalSource: ['', Validators.required],
    frequency: ['Annual' as Obligation['frequency']],
    status: ['ToConfirm' as Obligation['status']],
    nextDueDate: [''],
    owner: [''],
    reminderDaysBefore: [30, [Validators.required, Validators.min(0), Validators.max(365)]],
    lastSubmittedOn: [''],
    dueDateRule: ['', Validators.required],
    evidenceReference: [''],
    notes: [''],
  });
  protected readonly addForm = this.fb.group({ from: [today(), Validators.required], days: [5, Validators.required] });
  protected readonly countForm = this.fb.group({ from: [today(), Validators.required], to: [today(), Validators.required] });
  protected readonly holidayForm = this.fb.group({ date: ['', Validators.required], name: ['', Validators.required] });

  ngOnInit(): void {
    this.loadObligations();
    this.loadHolidays(this.year());
  }

  protected label(value: string): string {
    return humanize(value);
  }

  protected weekday(date: string): string {
    return new Date(`${date}T00:00:00`).toLocaleDateString('en-ZA', { weekday: 'long' });
  }

  protected startNew(): void {
    this.form.reset();
    this.error.set(null);
    this.editing.set('new');
  }

  protected startEdit(o: Obligation): void {
    this.form.reset({
      name: o.name,
      legalSource: o.legalSource,
      frequency: o.frequency,
      status: o.status,
      nextDueDate: o.nextDueDate ?? '',
      owner: o.owner ?? '',
      reminderDaysBefore: o.reminderDaysBefore,
      lastSubmittedOn: o.lastSubmittedOn ?? '',
      dueDateRule: o.dueDateRule,
      evidenceReference: o.evidenceReference ?? '',
      notes: o.notes ?? '',
    });
    this.error.set(null);
    this.editing.set(o.id);
  }

  protected save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Please complete the required fields.');
      return;
    }
    const v = this.form.getRawValue();
    const body: ObligationRequest = {
      name: v.name.trim(),
      legalSource: v.legalSource.trim(),
      frequency: v.frequency,
      dueDateRule: v.dueDateRule.trim(),
      nextDueDate: blankToNull(v.nextDueDate),
      owner: blankToNull(v.owner),
      status: v.status,
      reminderDaysBefore: v.reminderDaysBefore,
      evidenceReference: blankToNull(v.evidenceReference),
      notes: blankToNull(v.notes),
      lastSubmittedOn: blankToNull(v.lastSubmittedOn),
    };
    const editing = this.editing();

    this.busy.set(true);
    this.error.set(null);
    (editing === 'new' || editing === null ? this.api.createObligation(body) : this.api.updateObligation(editing, body)).subscribe({
      next: () => {
        this.busy.set(false);
        this.editing.set(null);
        this.loadObligations();
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }

  protected addDays(): void {
    const v = this.addForm.getRawValue();
    this.api.addBusinessDays(v.from, v.days).subscribe({
      next: (r) => this.addResult.set(r),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected countDays(): void {
    const v = this.countForm.getRawValue();
    this.api.countBusinessDays(v.from, v.to).subscribe({
      next: (r) => this.countResult.set(r),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected loadHolidays(year: number): void {
    this.api.holidays(year).subscribe({
      next: (rows) => {
        this.year.set(year);
        this.holidays.set(rows);
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected addHoliday(): void {
    if (this.holidayForm.invalid) return;
    const v = this.holidayForm.getRawValue();
    this.api.addHoliday(v.date, v.name.trim()).subscribe({
      next: () => {
        this.holidayForm.reset();
        this.loadHolidays(Number(v.date.slice(0, 4)));
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected removeHoliday(id: number): void {
    this.api.removeHoliday(id).subscribe({
      next: () => this.loadHolidays(this.year()),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private loadObligations(): void {
    this.api.obligations().subscribe({
      next: (rows) => {
        this.obligations.set(rows);
        this.loading.set(false);
      },
      error: (e: unknown) => {
        this.loading.set(false);
        this.error.set(apiError(e));
      },
    });
  }
}
