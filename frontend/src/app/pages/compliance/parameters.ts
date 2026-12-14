import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { humanize, today } from '../../core/format';
import { ParameterOverview, RegulatoryParameter, VERIFICATION_STATUSES } from '../../core/models';
import { Badge } from '../../shared/badge';

function tomorrow(): string {
  const d = new Date();
  d.setDate(d.getDate() + 1);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

@Component({
  selector: 'app-parameters',
  imports: [ReactiveFormsModule, DatePipe, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Legal parameters</h1>
        <span class="sub">Every legal and policy number, with the date it applies from. A change needs a second person to approve it.</span>
        <span class="spacer"></span>
        <label class="row">As at <input type="date" [value]="asAt()" (change)="setAsAt($any($event.target).value)" /></label>
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      @if (overview(); as o) {
        @if (o.blockingIssues.length) {
          <div class="alert info">
            <strong>Production lending stays blocked until these are settled ({{ o.blockingIssues.length }}):</strong>
            <ul class="checklist">
              @for (issue of o.blockingIssues; track issue) { <li class="missing">{{ issue }}</li> }
            </ul>
          </div>
        }

        @if (pending().length) {
          <div class="card">
            <h2>Waiting for approval</h2>
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Parameter</th><th>Proposed value</th><th>From</th><th>Proposed by</th><th>Reason</th><th></th></tr></thead>
                <tbody>
                  @for (p of pending(); track p.id) {
                    <tr>
                      <td>{{ p.name }}<div class="muted">{{ p.key }}</div></td>
                      <td>{{ p.value }} {{ p.unit }} <app-badge [value]="p.verification" /></td>
                      <td class="nowrap">{{ p.effectiveFrom }}</td>
                      <td>{{ p.proposedBy }}<div class="muted">{{ p.proposedAt | date: 'medium' }}</div></td>
                      <td class="muted">{{ p.changeReason }}</td>
                      <td class="right nowrap">
                        @if (auth.canManageCompliance()) {
                          <button class="btn sm good" type="button" [disabled]="busy() || p.proposedBy === auth.username()"
                            [title]="p.proposedBy === auth.username() ? 'A different user must approve your change.' : ''"
                            (click)="review(p, 'approve')">Approve</button>
                          <button class="btn sm danger" type="button" [disabled]="busy()" (click)="review(p, 'reject')">Reject</button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
          </div>
        }

        @if (proposing(); as target) {
          <form class="card mt" [formGroup]="form" (ngSubmit)="submitProposal(target)">
            <h2>Propose a change: {{ target.name }}</h2>
            <p class="muted">Currently {{ target.value ?? 'empty' }} {{ target.unit }}. Source: {{ target.legalSource }}.</p>
            <div class="form-grid">
              <div class="field"><label for="value">New value ({{ typeHint(target) }})</label><input id="value" formControlName="value" /></div>
              <div class="field"><label for="from">Takes effect on</label><input id="from" type="date" formControlName="effectiveFrom" /></div>
              <div class="field">
                <label for="verification">Verification</label>
                <select id="verification" formControlName="verification">
                  @for (v of verifications; track v) { <option [value]="v">{{ label(v) }}</option> }
                </select>
              </div>
              <div class="field"><label for="source">Legal source (optional)</label><input id="source" formControlName="legalSource" /></div>
              <div class="field wide"><label for="why">Reason for the change</label><input id="why" formControlName="changeReason" /></div>
            </div>
            <div class="actions">
              <button class="btn primary" type="submit" [disabled]="busy()">Submit for approval</button>
              <button class="btn" type="button" (click)="proposing.set(null)">Cancel</button>
            </div>
          </form>
        }

        <div class="card mt table-wrap">
          <table class="table">
            <thead>
              <tr><th>Parameter</th><th>Value</th><th>Status</th><th>Source</th><th>From</th><th></th></tr>
            </thead>
            <tbody>
              @for (p of o.parameters; track p.id) {
                <tr>
                  <td>
                    {{ p.name }}
                    @if (p.isMandatory) { <span class="badge">Mandatory</span> }
                    <div class="muted">{{ p.category }} · {{ p.key }}</div>
                  </td>
                  <td>{{ shortValue(p) }} <span class="muted">{{ p.unit }}</span></td>
                  <td><app-badge [value]="p.verification" /></td>
                  <td class="muted">{{ p.legalSource }}</td>
                  <td class="nowrap">{{ p.effectiveFrom }}</td>
                  <td class="right nowrap">
                    <button class="btn sm" type="button" (click)="toggleHistory(p)">History</button>
                    @if (auth.canManageCompliance()) {
                      <button class="btn sm" type="button" (click)="startProposal(p)">Change</button>
                    }
                  </td>
                </tr>
                @if (historyKey() === p.key) {
                  <tr>
                    <td colspan="6">
                      <table class="table">
                        <thead><tr><th>From</th><th>To</th><th>Value</th><th>Status</th><th>Proposed by</th><th>Reviewed by</th><th>Reason</th></tr></thead>
                        <tbody>
                          @for (h of history(); track h.id) {
                            <tr>
                              <td class="nowrap">{{ h.effectiveFrom }}</td>
                              <td class="nowrap">{{ h.effectiveTo ?? '—' }}</td>
                              <td>{{ shortValue(h) }}</td>
                              <td><app-badge [value]="h.status" /></td>
                              <td>{{ h.proposedBy }}</td>
                              <td>{{ h.reviewedBy ?? '—' }}</td>
                              <td class="muted">{{ h.reviewNote || h.changeReason }}</td>
                            </tr>
                          }
                        </tbody>
                      </table>
                    </td>
                  </tr>
                }
              }
            </tbody>
          </table>
        </div>
      } @else if (!error()) {
        <div class="card empty">Loading…</div>
      }
    </div>
  `,
})
export class ParametersPage implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly verifications = VERIFICATION_STATUSES;
  protected readonly asAt = signal(today());
  protected readonly overview = signal<ParameterOverview | null>(null);
  protected readonly pending = signal<RegulatoryParameter[]>([]);
  protected readonly history = signal<RegulatoryParameter[]>([]);
  protected readonly historyKey = signal<string | null>(null);
  protected readonly proposing = signal<RegulatoryParameter | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    value: ['', Validators.required],
    effectiveFrom: [tomorrow(), Validators.required],
    verification: ['Verified' as RegulatoryParameter['verification']],
    legalSource: [''],
    changeReason: ['', Validators.required],
  });

  ngOnInit(): void {
    this.load();
  }

  protected label(value: string): string {
    return humanize(value);
  }

  protected setAsAt(value: string): void {
    if (!value) return;
    this.asAt.set(value);
    this.load();
  }

  // Long JSON values (such as the minimum expenses table) are shortened in the list.
  protected shortValue(p: RegulatoryParameter): string {
    const value = p.value ?? '— not set —';
    return value.length > 60 ? `${value.slice(0, 57)}…` : value;
  }

  protected typeHint(p: RegulatoryParameter): string {
    return humanize(p.valueType).toLowerCase();
  }

  protected toggleHistory(p: RegulatoryParameter): void {
    if (this.historyKey() === p.key) {
      this.historyKey.set(null);
      return;
    }
    this.api.parameterHistory(p.key).subscribe({
      next: (rows) => {
        this.history.set(rows);
        this.historyKey.set(p.key);
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected startProposal(p: RegulatoryParameter): void {
    this.form.reset({
      value: p.value ?? '',
      effectiveFrom: tomorrow(),
      verification: 'Verified',
      legalSource: '',
      changeReason: '',
    });
    this.message.set(null);
    this.error.set(null);
    this.proposing.set(p);
  }

  protected submitProposal(target: RegulatoryParameter): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Enter a value, an effective date and a reason.');
      return;
    }
    const v = this.form.getRawValue();
    this.busy.set(true);
    this.error.set(null);
    this.api
      .proposeParameter({
        key: target.key,
        value: v.value.trim(),
        effectiveFrom: v.effectiveFrom,
        verification: v.verification,
        legalSource: v.legalSource.trim() || null,
        changeReason: v.changeReason.trim(),
      })
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.proposing.set(null);
          this.message.set('Change submitted. A different user has to approve it before it takes effect.');
          this.load();
        },
        error: (e: unknown) => {
          this.busy.set(false);
          this.error.set(apiError(e));
        },
      });
  }

  protected review(p: RegulatoryParameter, decision: 'approve' | 'reject'): void {
    const note = decision === 'reject' ? prompt('Why is this change being rejected?') : prompt('Approval note (optional)') ?? '';
    if (note === null) return;

    this.busy.set(true);
    this.error.set(null);
    this.api.reviewParameter(p.id, decision, note.trim() || null).subscribe({
      next: () => {
        this.busy.set(false);
        this.message.set(decision === 'approve' ? 'Change approved.' : 'Change rejected.');
        this.load();
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }

  private load(): void {
    this.api.parameters(this.asAt()).subscribe({
      next: (o) => {
        this.overview.set(o);
        this.error.set(null);
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
    this.api.pendingParameters().subscribe({
      next: (rows) => this.pending.set(rows),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
    this.historyKey.set(null);
  }
}
