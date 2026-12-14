import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { blankToNull, humanize } from '../../core/format';
import { REGISTRATION_STATUSES, Registration } from '../../core/models';
import { Badge } from '../../shared/badge';

@Component({
  selector: 'app-registration',
  imports: [ReactiveFormsModule, DatePipe, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Registration and lending gate</h1>
        <span class="sub">No loan is paid out, no binding agreement issued and no marketing sent unless the gate is open.</span>
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      @if (reg(); as r) {
        <div class="stats">
          <div class="stat"><div class="label">Lending mode</div><div class="value"><app-badge [value]="r.gate.mode" /></div></div>
          <div class="stat"><div class="label">Registration</div><div class="value"><app-badge [value]="r.status" /></div></div>
          <div class="stat"><div class="label">NCR number</div><div class="value">{{ r.registrationNumber || '—' }}</div></div>
          <div class="stat" [class.bad]="r.emergencyStop"><div class="label">Emergency stop</div><div class="value">{{ r.emergencyStop ? 'ACTIVE' : 'Off' }}</div></div>
        </div>

        <div class="card">
          <h2>Gate decision</h2>
          <p>
            New applications and approvals are
            <strong>{{ r.gate.canOriginate ? 'allowed' : 'blocked' }}</strong>; money movement is
            <strong>{{ r.gate.canMoveMoney ? 'enabled' : 'disabled' }}</strong>.
          </p>
          @if (r.gate.reasons.length) {
            <ul class="checklist">
              @for (reason of r.gate.reasons; track reason) { <li class="missing">{{ reason }}</li> }
            </ul>
          } @else {
            <p class="muted">Registered, every mandatory legal value is confirmed, and sandbox mode is off.</p>
          }
        </div>

        @if (auth.canManageCompliance()) {
          <form class="card mt" [formGroup]="form" (ngSubmit)="saveRegistration()">
            <h2>Registration record</h2>
            <div class="form-grid">
              <div class="field">
                <label for="status">Status</label>
                <select id="status" formControlName="status">
                  @for (s of statuses; track s) { <option [value]="s">{{ label(s) }}</option> }
                </select>
              </div>
              <div class="field"><label for="number">NCR registration number</label><input id="number" formControlName="registrationNumber" /></div>
              <div class="field"><label for="cert">Certificate issue date</label><input id="cert" type="date" formControlName="certificateIssueDate" /></div>
              <div class="field"><label for="activities">Registered activities</label><input id="activities" formControlName="registeredActivities" /></div>
              <div class="field wide"><label for="conditions">Conditions</label><input id="conditions" formControlName="conditions" /></div>
              <div class="field wide">
                <label for="reason">Reason for the change (kept in the audit log)</label>
                <input id="reason" formControlName="reason" />
              </div>
            </div>
            <div class="actions"><button class="btn primary" type="submit" [disabled]="busy()">Save registration</button></div>
          </form>

          <div class="card mt">
            <h2>Sandbox mode</h2>
            <p class="muted">While on, every workflow runs but money cannot move and documents are marked TEST. Switch it off only when production lending is intended.</p>
            <div class="row">
              <input class="grow" placeholder="Reason" [formControl]="sandboxReason" />
              <button class="btn" type="button" [disabled]="busy()" (click)="toggleSandbox(r)">
                {{ r.sandboxMode ? 'Switch sandbox mode OFF' : 'Switch sandbox mode ON' }}
              </button>
            </div>
          </div>

          <div class="card mt">
            <h2>Emergency stop</h2>
            <p class="muted">Freezes new applications, approvals and disbursements. Servicing, statements and settlements keep working.</p>
            @if (r.emergencyStop) {
              <p>Active since {{ r.emergencyStopAt | date: 'medium' }}: {{ r.emergencyStopReason }}</p>
            }
            <div class="row">
              <input class="grow" placeholder="Reason" [formControl]="stopReason" />
              <button class="btn" [class.danger]="!r.emergencyStop" type="button" [disabled]="busy()" (click)="toggleStop(r)">
                {{ r.emergencyStop ? 'Release emergency stop' : 'Activate emergency stop' }}
              </button>
            </div>
          </div>
        }

        @if (auth.hasRole('ComplianceOfficer') && r.status === 'Applied') {
          <div class="card mt">
            <h2>Override while registration is only applied for</h2>
            <p class="muted">Only a compliance officer may let the Applied status unlock production lending. Record the legal advice relied on.</p>
            @if (r.appliedOverride) {
              <p>On, set by {{ r.appliedOverrideBy }} on {{ r.appliedOverrideAt | date: 'medium' }}.</p>
            }
            <div class="field wide">
              <label for="advice">Legal advice relied on</label>
              <textarea id="advice" rows="3" [formControl]="legalAdvice"></textarea>
            </div>
            <div class="actions">
              <button class="btn" type="button" [disabled]="busy()" (click)="toggleOverride(r)">
                {{ r.appliedOverride ? 'Switch override OFF' : 'Switch override ON' }}
              </button>
            </div>
          </div>
        }

        <p class="muted mt">Last changed {{ r.updatedAt | date: 'medium' }}{{ r.updatedBy ? ' by ' + r.updatedBy : '' }}.</p>
      } @else if (!error()) {
        <div class="card empty">Loading…</div>
      }
    </div>
  `,
})
export class RegistrationPage implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);
  private readonly fb = inject(FormBuilder).nonNullable;

  protected readonly statuses = REGISTRATION_STATUSES;
  protected readonly reg = signal<Registration | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  protected readonly form = this.fb.group({
    status: ['NotApplied' as Registration['status']],
    registrationNumber: [''],
    certificateIssueDate: [''],
    registeredActivities: [''],
    conditions: [''],
    reason: ['', Validators.required],
  });
  protected readonly sandboxReason = this.fb.control('', Validators.required);
  protected readonly stopReason = this.fb.control('', Validators.required);
  protected readonly legalAdvice = this.fb.control('');

  ngOnInit(): void {
    this.api.registration().subscribe({
      next: (r) => this.apply(r),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected label(value: string): string {
    return humanize(value);
  }

  protected saveRegistration(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Give a reason for the change.');
      return;
    }
    const v = this.form.getRawValue();
    this.run(
      this.api.updateRegistration({
        status: v.status,
        registrationNumber: blankToNull(v.registrationNumber),
        certificateIssueDate: blankToNull(v.certificateIssueDate),
        registeredActivities: blankToNull(v.registeredActivities),
        conditions: blankToNull(v.conditions),
        reason: v.reason.trim(),
      }),
      'Registration saved.',
    );
    this.form.controls.reason.reset('');
  }

  protected toggleSandbox(r: Registration): void {
    if (this.sandboxReason.invalid) return this.error.set('Give a reason.');
    this.run(this.api.setSandbox(!r.sandboxMode, this.sandboxReason.value.trim()), 'Sandbox mode updated.');
    this.sandboxReason.reset('');
  }

  protected toggleStop(r: Registration): void {
    if (this.stopReason.invalid) return this.error.set('Give a reason.');
    this.run(this.api.setEmergencyStop(!r.emergencyStop, this.stopReason.value.trim()), 'Emergency stop updated.');
    this.stopReason.reset('');
  }

  protected toggleOverride(r: Registration): void {
    this.run(this.api.setAppliedOverride(!r.appliedOverride, blankToNull(this.legalAdvice.value)), 'Override updated.');
  }

  private run(request: Observable<Registration>, done: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    request.subscribe({
      next: (r) => {
        this.busy.set(false);
        this.message.set(done);
        this.apply(r);
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }

  private apply(r: Registration): void {
    this.reg.set(r);
    this.form.patchValue({
      status: r.status,
      registrationNumber: r.registrationNumber ?? '',
      certificateIssueDate: r.certificateIssueDate ?? '',
      registeredActivities: r.registeredActivities ?? '',
      conditions: r.conditions ?? '',
    });
  }
}
