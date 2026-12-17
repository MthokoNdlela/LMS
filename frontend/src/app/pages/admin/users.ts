import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { humanize } from '../../core/format';
import { Role, STAFF_ROLES, StaffUser } from '../../core/models';

@Component({
  selector: 'app-users',
  imports: [ReactiveFormsModule, DatePipe],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Users and roles</h1>
        <span class="sub">Staff accounts. Applicants register themselves and are not listed here.</span>
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }

      <form class="card" [formGroup]="form" (ngSubmit)="create()">
        <h2>New staff account</h2>
        <div class="form-grid">
          <div class="field"><label for="username">Username</label><input id="username" formControlName="username" autocomplete="off" /></div>
          <div class="field"><label for="password">Temporary password</label><input id="password" type="password" formControlName="password" autocomplete="new-password" /></div>
          <div class="field">
            <label for="role">Role</label>
            <select id="role" formControlName="role">
              @for (r of roles; track r) { <option [value]="r">{{ label(r) }}</option> }
            </select>
          </div>
          <div class="field">
            <label for="ends">Access ends{{ form.controls.role.value === 'Auditor' ? ' (required)' : ' (optional)' }}</label>
            <input id="ends" type="date" formControlName="accessEnds" />
          </div>
          <div class="field">
            <label for="why">Why this person needs access{{ form.controls.role.value === 'Auditor' ? ' (required)' : '' }}</label>
            <input id="why" formControlName="accessReason" placeholder="For example: NCR inspection, March 2026" />
          </div>
        </div>
        <div class="actions"><button class="btn primary" type="submit" [disabled]="busy()">Create account</button></div>
      </form>

      <div class="card mt table-wrap">
        @if (users().length === 0) {
          <div class="empty">{{ loading() ? 'Loading…' : 'No staff accounts.' }}</div>
        } @else {
          <table class="table">
            <thead><tr><th>Username</th><th>Role</th><th>Access</th><th>Created</th></tr></thead>
            <tbody>
              @for (u of users(); track u.id) {
                <tr [class.overdue]="u.accessEnded">
                  <td>{{ u.username }} @if (u.username === auth.username()) { <span class="muted">(you)</span> }</td>
                  <td>
                    <select [value]="u.role" [disabled]="u.username === auth.username()" (change)="changeRole(u, $any($event.target).value)" [attr.aria-label]="'Role for ' + u.username">
                      @for (r of roles; track r) { <option [value]="r" [selected]="r === u.role">{{ label(r) }}</option> }
                    </select>
                  </td>
                  <td>
                    @if (u.accessEnded) { <span class="badge bad">Ended {{ u.accessExpiresAt | date: 'mediumDate' }}</span> }
                    @else if (u.accessExpiresAt) { <span class="badge warn">Until {{ u.accessExpiresAt | date: 'medium' }}</span> }
                    @else { <span class="muted">No end date</span> }
                    @if (u.accessReason) { <div class="muted">{{ u.accessReason }}</div> }
                    @if (u.username !== auth.username()) {
                      <div class="row">
                        <input #until type="date" [attr.aria-label]="'New end date for ' + u.username" />
                        <input #reason placeholder="Reason" [attr.aria-label]="'Reason for ' + u.username" />
                        <button class="btn sm" type="button" [disabled]="busy()" (click)="setAccess(u, until.value, reason.value)">Set end date</button>
                        @if (!u.accessEnded) { <button class="btn sm danger" type="button" [disabled]="busy()" (click)="endAccess(u, reason.value)">End access now</button> }
                      </div>
                    }
                  </td>
                  <td class="nowrap">{{ u.createdAt | date: 'medium' }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>

      <div class="card mt">
        <h2>What each role can do</h2>
        <ul>
          <li><strong>Administrator</strong>: everything, including loan products, users and customer deletion.</li>
          <li><strong>Compliance officer</strong>: registration, legal parameters, the compliance calendar and holidays.</li>
          <li><strong>Credit officer</strong>: document checks, affordability assessments and credit decisions.</li>
          <li><strong>Collections agent</strong>: collection activities and promises to pay.</li>
          <li><strong>Finance</strong>: payments; identity numbers are masked.</li>
          <li><strong>Auditor</strong>: read-only access until the end date; every request is logged and nothing can be changed. Identity numbers are masked.</li>
        </ul>
      </div>
    </div>
  `,
})
export class UsersPage implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly roles = STAFF_ROLES;
  protected readonly users = signal<StaffUser[]>([]);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(FormBuilder).nonNullable.group({
    username: ['', [Validators.required, Validators.minLength(3)]],
    password: ['', [Validators.required, Validators.minLength(8)]],
    role: ['CreditOfficer' as Role],
    accessEnds: [''],
    accessReason: [''],
  });

  ngOnInit(): void {
    this.load();
  }

  protected label(role: string): string {
    return humanize(role);
  }

  // The end date picked is the end of that day, in UTC.
  private endOfDay(date: string): string | null {
    return date ? `${date}T23:59:59Z` : null;
  }

  protected create(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('Enter a username (3+ characters) and a password (8+ characters).');
      return;
    }
    const v = this.form.getRawValue();
    if (v.role === 'Auditor' && (!v.accessEnds || !v.accessReason.trim())) {
      this.error.set('An auditor needs an end date and a reason for the access.');
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.api.createStaffUser(v.username.trim(), v.password, v.role, { accessExpiresAt: this.endOfDay(v.accessEnds), accessReason: v.accessReason.trim() || null }).subscribe({
      next: () => {
        this.busy.set(false);
        this.form.reset({ username: '', password: '', role: v.role, accessEnds: '', accessReason: '' });
        this.load();
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }

  protected setAccess(user: StaffUser, until: string, reason: string): void {
    if (!reason.trim()) { this.error.set('Give a reason for the change.'); return; }
    this.run(this.api.setUserAccess(user.id, this.endOfDay(until), reason.trim()));
  }

  protected endAccess(user: StaffUser, reason: string): void {
    if (!reason.trim()) { this.error.set('Give a reason for ending the access.'); return; }
    this.run(this.api.revokeUserAccess(user.id, reason.trim()));
  }

  private run(call: Observable<StaffUser>): void {
    this.busy.set(true);
    this.error.set(null);
    call.subscribe({
      next: () => { this.busy.set(false); this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected changeRole(user: StaffUser, role: Role): void {
    if (role === user.role) return;
    this.error.set(null);
    this.api.changeUserRole(user.id, role).subscribe({
      next: () => this.load(),
      error: (e: unknown) => {
        this.error.set(apiError(e));
        this.load();
      },
    });
  }

  private load(): void {
    this.api.users().subscribe({
      next: (users) => {
        this.users.set(users);
        this.loading.set(false);
      },
      error: (e: unknown) => {
        this.loading.set(false);
        this.error.set(apiError(e));
      },
    });
  }
}
