import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError, apiErrorFromBlob } from '../../core/errors';
import { CertificateView, ExportRecordView, IntegrityView, PremisesItem } from '../../core/models';

// Module 9.7: extracts for an inspector, the stored registration certificate and where it is displayed.
@Component({
  selector: 'app-inspection',
  imports: [DatePipe],
  template: `
    @if (error()) { <div class="alert error">{{ error() }}</div> }
    @if (message()) { <div class="alert success">{{ message() }}</div> }

    <div class="card">
      <h2>Exports and extracts</h2>
      <p class="muted">Choose why you are exporting. The purpose is recorded with every export, with your name and a hash of the file.</p>
      <div class="row">
        <select #purpose aria-label="Purpose of the export" (change)="chosen.set(purpose.value)">
          <option value="">Choose a purpose…</option>
          @for (p of purposes(); track p) { <option [value]="p">{{ p }}</option> }
        </select>
        <label class="muted" for="from">From</label><input #from id="from" type="date" />
        <label class="muted" for="to">To</label><input #to id="to" type="date" />
      </div>
      <div class="row mt">
        <button class="btn" type="button" [disabled]="busy() || !chosen()" (click)="csv('extracts/agreements.csv', 'agreements.csv', from.value, to.value)">All agreements</button>
        <button class="btn" type="button" [disabled]="busy() || !chosen()" (click)="csv('extracts/declined-applications.csv', 'declined-applications.csv', from.value, to.value)">Declined applications with reasons</button>
        <button class="btn" type="button" [disabled]="busy() || !chosen()" (click)="csv('extracts/default-notices.csv', 'default-notices.csv', from.value, to.value)">Default notices with proof of delivery</button>
        <button class="btn" type="button" [disabled]="busy() || !chosen()" (click)="csv('dashboard/metrics.csv', 'metrics.csv', '', '')">Dashboard figures</button>
      </div>
      <div class="row mt">
        <input #loan type="number" min="1" placeholder="Loan id" style="width: 120px" aria-label="Loan id" />
        <button class="btn primary" type="button" [disabled]="busy() || !chosen() || !loan.value" (click)="loanFile(loan.value)">Download the loan file</button>
        <span class="muted">One indexed package with a hash for every section.</span>
      </div>
    </div>

    <div class="card mt">
      <h2>Stored records</h2>
      <p class="muted">Applications, quotations, agreements, statements, notices and messages cannot be edited or deleted. This recomputes each hash to prove nothing was changed outside the system.</p>
      <div class="row">
        <button class="btn" type="button" [disabled]="busy()" (click)="checkIntegrity()">Check the stored records</button>
        @if (integrity(); as r) {
          @if (r.ok) { <span class="badge good">Every record matches its hash</span> }
          @else { <span class="badge bad">{{ r.failures.length }} record(s) do not match</span> }
          <span class="muted">Checked {{ r.checkedAt | date: 'medium' }}</span>
        }
      </div>
      @if (integrity()?.failures?.length) {
        <ul>@for (f of integrity()!.failures; track f.record + f.id) { <li>{{ f.detail }}</li> }</ul>
      }
    </div>

    <div class="card mt">
      <h2>Registration certificate</h2>
      @if (certificate(); as c) {
        <p>Registration number <strong>{{ c.registrationNumber }}</strong>. File {{ c.fileName }} ({{ c.sizeBytes }} bytes), stored {{ c.uploadedAt | date: 'medium' }} by {{ c.uploadedBy }}.
          <span class="muted">Hash {{ c.contentHash.slice(0, 16) }}</span></p>
        <div class="row"><button class="btn" type="button" [disabled]="busy()" (click)="downloadCertificate(c.fileName)">Open the certificate</button></div>
      } @else {
        <div class="alert warn">The certificate is not stored in the system yet.</div>
      }
      @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
        <div class="row mt">
          <input #file type="file" accept="application/pdf,image/png,image/jpeg" aria-label="Certificate file" />
          <button class="btn primary" type="button" [disabled]="busy()" (click)="upload(file)">Store {{ certificate() ? 'a new' : 'the' }} certificate</button>
        </div>
        <p class="muted">PDF, PNG or JPEG, up to 5 MB. The registration number must be recorded first. Earlier certificates are kept.</p>
      }
    </div>

    <div class="card mt table-wrap">
      <h2>Premises</h2>
      <p class="muted">The certificate must be displayed at every place the company conducts its registered activities.</p>
      @if (premises().length === 0) { <div class="empty">No premises recorded.</div> } @else {
        <table class="table">
          <thead><tr><th>Premises</th><th>Display</th><th></th></tr></thead>
          <tbody>
            @for (p of premises(); track p.premises.id) {
              <tr [class.overdue]="p.reminderDue && p.premises.isActive">
                <td>{{ p.premises.name }}<div class="muted">{{ p.premises.address }}</div>@if (!p.premises.isActive) { <span class="badge neutral">Closed</span> }</td>
                <td>
                  @if (p.reminder) { <span class="badge warn">Reminder</span> <div>{{ p.reminder }}</div> }
                  @else { <span class="badge good">On display</span> <div class="muted">Confirmed {{ p.premises.displayConfirmedOn }} by {{ p.premises.displayConfirmedBy }}</div> }
                </td>
                <td class="right nowrap">
                  @if (auth.hasRole('Administrator', 'ComplianceOfficer') && p.premises.isActive) {
                    <button class="btn sm good" type="button" [disabled]="busy()" (click)="confirm(p.premises.id)">Confirm it is on display</button>
                    <button class="btn sm" type="button" [disabled]="busy()" (click)="close(p.premises.id)">Close premises</button>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
      @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
        <div class="row mt">
          <input #pname placeholder="Name, for example Durban branch" />
          <input #paddr placeholder="Address" style="min-width: 280px" />
          <button class="btn" type="button" [disabled]="busy()" (click)="addPremises(pname.value, paddr.value)">Add premises</button>
        </div>
      }
    </div>

    <div class="card mt table-wrap">
      <h2>Export register</h2>
      @if (exports().length === 0) { <div class="empty">Nothing has been exported yet.</div> } @else {
        <table class="table">
          <thead><tr><th>When</th><th>Who</th><th>What</th><th>Purpose</th><th class="num">Rows</th><th>Hash</th></tr></thead>
          <tbody>
            @for (e of exports(); track e.id) {
              <tr>
                <td class="nowrap">{{ e.at | date: 'medium' }}</td><td>{{ e.exportedBy }}</td>
                <td>{{ e.kind }}<div class="muted">{{ e.scope }}</div></td><td>{{ e.purpose }}</td><td class="num">{{ e.rowCount }}</td>
                <td class="muted">{{ e.contentHash.slice(0, 12) }}</td>
              </tr>
            }
          </tbody>
        </table>
      }
    </div>
  `,
})
export class Inspection implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly purposes = signal<string[]>([]);
  protected readonly chosen = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly integrity = signal<IntegrityView | null>(null);
  protected readonly certificate = signal<CertificateView | null>(null);
  protected readonly premises = signal<PremisesItem[]>([]);
  protected readonly exports = signal<ExportRecordView[]>([]);

  ngOnInit(): void {
    const fail = (e: unknown) => this.error.set(apiError(e));
    this.api.getJson<string[]>('export-purposes').subscribe({ next: (v) => this.purposes.set(v), error: fail });
    this.loadCertificate();
    this.api.getJson<PremisesItem[]>('registration/premises').subscribe({ next: (v) => this.premises.set(v), error: fail });
    this.loadExports();
  }

  private loadCertificate(): void {
    // A missing certificate is a normal state (404), not an error.
    this.api.getJson<CertificateView>('registration/certificate').subscribe({ next: (v) => this.certificate.set(v), error: () => this.certificate.set(null) });
  }

  private loadExports(): void {
    this.api.getJson<ExportRecordView[]>('exports').subscribe({ next: (v) => this.exports.set(v), error: (e) => this.error.set(apiError(e)) });
  }

  private save(blob: Blob, name: string): void {
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = name;
    link.click();
    URL.revokeObjectURL(url);
  }

  private download(path: string, query: Record<string, string | undefined>, name: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.api.getBlob(path, query).subscribe({
      next: (blob) => { this.busy.set(false); this.save(blob, name); this.message.set(`${name} downloaded.`); this.loadExports(); },
      error: async (e: unknown) => { this.busy.set(false); this.error.set(await apiErrorFromBlob(e)); },
    });
  }

  protected csv(path: string, name: string, from: string, to: string): void {
    this.download(path, { purpose: this.chosen(), from: from || undefined, to: to || undefined }, name);
  }

  protected loanFile(loanId: string): void {
    this.download(`loans/${loanId}/loan-file`, { purpose: this.chosen() }, `loan-file-${loanId}.json`);
  }

  protected downloadCertificate(name: string): void {
    this.download('registration/certificate/file', {}, name);
  }

  protected checkIntegrity(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.getJson<IntegrityView>('records/integrity').subscribe({
      next: (v) => { this.busy.set(false); this.integrity.set(v); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected upload(input: HTMLInputElement): void {
    const file = input.files?.[0];
    if (!file) { this.error.set('Choose the certificate file first.'); return; }
    const form = new FormData();
    form.append('file', file);
    this.act(this.api.upload('registration/certificate', form), 'The certificate is stored.', () => { input.value = ''; this.loadCertificate(); });
  }

  protected confirm(id: number): void { this.act(this.api.postJson(`registration/premises/${id}/confirm-display`), 'Display confirmed.'); }
  protected close(id: number): void { this.act(this.api.postJson(`registration/premises/${id}/close`), 'Premises closed.'); }
  protected addPremises(name: string, address: string): void { this.act(this.api.postJson('registration/premises', { name, address }), 'Premises added.'); }

  private act<T>(call: Observable<T>, ok: string, after?: () => void): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => {
        this.busy.set(false);
        this.message.set(ok);
        after?.();
        this.api.getJson<PremisesItem[]>('registration/premises').subscribe({ next: (v) => this.premises.set(v) });
      },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
