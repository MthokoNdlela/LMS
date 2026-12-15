import { DecimalPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { humanize } from '../../core/format';
import { Feature, ModelCheck, ModelRole, Monitoring, ProhibitedInfo, ScoringModel } from '../../core/models';
import { Badge } from '../../shared/badge';

@Component({
  selector: 'app-models',
  imports: [ReactiveFormsModule, DecimalPipe, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Scoring models</h1>
        <span class="sub">Versioned and approved by a second person. A model can never use a protected ground.</span>
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      @if (prohibited(); as p) {
        <div class="card">
          <h2>Prohibited inputs</h2>
          <p class="muted">{{ p.note }}</p>
          <p><strong>Never allowed:</strong> {{ p.grounds.join(', ') }}.</p>
          <p class="muted"><strong>Flagged proxies (need review):</strong> {{ proxyList(p) }}.</p>
        </div>
      }

      <div class="card mt table-wrap">
        <h2>Model versions</h2>
        @if (models().length === 0) {
          <div class="empty">No models yet.</div>
        } @else {
          <table class="table">
            <thead><tr><th>Model</th><th>Role</th><th>Status</th><th>Variables</th><th class="num">Base / cut-off</th><th>Approval</th><th></th></tr></thead>
            <tbody>
              @for (m of models(); track m.id) {
                <tr>
                  <td>{{ m.label }}<div class="muted">by {{ m.author }}</div></td>
                  <td>{{ m.role }}</td>
                  <td><app-badge [value]="m.status" /></td>
                  <td class="muted">@for (v of m.variables; track v.name) { <div>{{ v.name }} × {{ v.weight }}</div> }</td>
                  <td class="num">{{ m.baseScore | number: '1.0-2' }} / {{ m.cutOff | number: '1.0-2' }}</td>
                  <td class="muted">@if (m.approver) { {{ m.approver }}, effective {{ m.effectiveFrom }} } @else { Waiting for approval }
                    <div>{{ test(m) }}</div></td>
                  <td class="right nowrap">
                    @if (auth.canManageCompliance() && m.status === 'Draft') {
                      <button class="btn sm good" type="button" [disabled]="busy()" (click)="approve(m, 'Champion')">Approve as champion</button>
                      <button class="btn sm" type="button" [disabled]="busy()" (click)="approve(m, 'Challenger')">Approve as challenger</button>
                    }
                    @if (auth.canManageCompliance() && m.status === 'Approved') {
                      <button class="btn sm danger" type="button" [disabled]="busy()" (click)="retire(m)">Retire</button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>

      @if (auth.hasRole('Administrator', 'CreditOfficer')) {
        <form class="card mt" [formGroup]="form" (ngSubmit)="create()">
          <h2>New version</h2>
          <div class="form-grid">
            <div class="field"><label for="name">Model name</label><input id="name" formControlName="name" /></div>
            <div class="field"><label for="base">Base score</label><input id="base" type="number" formControlName="baseScore" /></div>
            <div class="field"><label for="cut">Cut-off</label><input id="cut" type="number" formControlName="cutOff" /></div>
            <div class="field wide"><label for="notes">Notes</label><input id="notes" formControlName="notes" /></div>
          </div>
          <h3>Variables and weights</h3>
          <table class="table">
            <thead><tr><th>Use</th><th>Variable</th><th>What it is</th><th class="num">Weight</th></tr></thead>
            <tbody>
              @for (f of features(); track f.name) {
                <tr>
                  <td><input type="checkbox" [checked]="chosen()[f.name] !== undefined" (change)="choose(f.name, $any($event.target).checked)" /></td>
                  <td>{{ f.name }}</td>
                  <td class="muted">{{ f.description }}</td>
                  <td class="num"><input type="number" step="0.1" style="width: 90px" [value]="chosen()[f.name] ?? ''" [disabled]="chosen()[f.name] === undefined"
                    (input)="setWeight(f.name, $any($event.target).value)" /></td>
                </tr>
              }
            </tbody>
          </table>
          <h3>Try another variable</h3>
          <div class="row">
            <input class="grow" [formControl]="custom" placeholder="For example Age or Gender, to see it refused" />
            <button class="btn" type="button" (click)="checkCustom()">Check it</button>
          </div>
          @if (checkResult(); as c) {
            @for (x of c.prohibited; track x) { <div class="alert error mt">{{ x }}</div> }
            @for (x of c.unknown; track x) { <div class="alert info mt">{{ x }}</div> }
            @for (x of c.proxies; track x) { <div class="alert info mt">{{ x }}. Flagged for review.</div> }
            @if (c.isAcceptable && !c.proxies.length) { <div class="alert success mt">That variable is acceptable.</div> }
          }
          <div class="actions"><button class="btn primary" type="submit" [disabled]="busy()">Save as a draft</button></div>
        </form>
      }

      @if (auth.canViewAudit()) {
        <div class="card mt">
          <div class="row"><h2>Outcome monitoring</h2><span class="spacer"></span><button class="btn" type="button" (click)="loadMonitoring()">Run the report</button></div>
          <p class="muted">Approval rates and pricing across customer groups, using only information we lawfully hold.</p>
          @if (report(); as r) {
            <p class="muted">{{ r.decisions }} applications. {{ r.method }}</p>
            <div class="table-wrap">
              <table class="table">
                <thead><tr><th>Group</th><th class="num">Applications</th><th class="num">Approved</th><th class="num">Declined</th><th class="num">Referred</th><th class="num">Approval rate</th><th class="num">Avg monthly rate</th><th>Main decline reason</th><th></th></tr></thead>
                <tbody>
                  @for (g of r.groups; track g.dimension + g.group) {
                    <tr [class.overdue]="g.materialDisparity">
                      <td>{{ g.dimension }}: <strong>{{ label(g.group) }}</strong></td>
                      <td class="num">{{ g.applications }}</td><td class="num">{{ g.approved }}</td><td class="num">{{ g.declined }}</td><td class="num">{{ g.referred }}</td>
                      <td class="num">{{ g.approvalRatePercent | number: '1.0-1' }}%</td><td class="num">{{ g.averageMonthlyRate | number: '1.0-2' }}%</td>
                      <td class="muted">{{ g.topDeclineReason ? label(g.topDeclineReason) : '' }}</td>
                      <td>@if (g.materialDisparity) { <span class="badge bad">Material disparity</span> }</td>
                    </tr>
                  }
                </tbody>
              </table>
            </div>
            @if (r.challengers.length) {
              <h3>Challengers (shadow runs, no effect on customers)</h3>
              <table class="table">
                <thead><tr><th>Model</th><th class="num">Applications</th><th class="num">Would approve</th><th class="num">Live approved</th><th class="num">Disagreements</th><th class="num">Average score</th></tr></thead>
                <tbody>
                  @for (c of r.challengers; track c.modelId) {
                    <tr><td>{{ c.model }}</td><td class="num">{{ c.applications }}</td><td class="num">{{ c.wouldApprove }}</td><td class="num">{{ c.liveApproved }}</td><td class="num">{{ c.disagreements }}</td><td class="num">{{ c.averageScore | number: '1.0-1' }}</td></tr>
                  }
                </tbody>
              </table>
            }
          }
        </div>
      }
    </div>
  `,
})
export class ModelsPage implements OnInit {
  private readonly api = inject(Api);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly auth = inject(AuthService);

  protected readonly models = signal<ScoringModel[]>([]);
  protected readonly features = signal<Feature[]>([]);
  protected readonly prohibited = signal<ProhibitedInfo | null>(null);
  protected readonly chosen = signal<Record<string, number>>({});
  protected readonly checkResult = signal<ModelCheck | null>(null);
  protected readonly report = signal<Monitoring | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  protected readonly form = this.fb.group({
    name: ['', Validators.required],
    baseScore: [0, Validators.required],
    cutOff: [400, Validators.required],
    notes: [''],
  });
  protected readonly custom = this.fb.control('');

  ngOnInit(): void {
    this.load();
    this.api.features().subscribe((f) => this.features.set(f));
    this.api.prohibited().subscribe((p) => this.prohibited.set(p));
  }

  protected label(value: string): string {
    return humanize(value);
  }

  protected proxyList(p: ProhibitedInfo): string {
    return p.proxies.map((x) => x.variable).join(', ');
  }

  protected test(m: ScoringModel): string {
    try {
      const t = JSON.parse(m.testResultsJson) as { cases?: number; meanScore?: number; shareAtOrAboveCutOffPercent?: number };
      return t.cases ? `Tested on ${t.cases} cases: mean score ${t.meanScore}, ${t.shareAtOrAboveCutOffPercent}% at or above the cut-off` : 'No test cases on file';
    } catch {
      return '';
    }
  }

  protected choose(name: string, on: boolean): void {
    this.chosen.update((c) => {
      const next = { ...c };
      if (on) next[name] = next[name] ?? 1;
      else delete next[name];
      return next;
    });
  }

  protected setWeight(name: string, value: string): void {
    this.chosen.update((c) => ({ ...c, [name]: Number(value) }));
  }

  private body() {
    const v = this.form.getRawValue();
    return {
      name: v.name.trim(),
      baseScore: v.baseScore,
      cutOff: v.cutOff,
      notes: v.notes.trim() || null,
      variables: Object.entries(this.chosen()).map(([name, weight]) => ({ name, weight })),
    };
  }

  protected checkCustom(): void {
    const name = this.custom.value.trim();
    if (!name) return;
    this.api.checkModel({ ...this.body(), variables: [{ name, weight: 1 }] }).subscribe({
      next: (c) => this.checkResult.set(c),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected create(): void {
    if (this.form.invalid || Object.keys(this.chosen()).length === 0) {
      this.error.set('Give the model a name and choose at least one variable.');
      return;
    }
    this.run(this.api.createModel(this.body()), 'Draft saved. A different person has to approve it.');
  }

  protected approve(m: ScoringModel, role: ModelRole): void {
    this.run(this.api.approveModel(m.id, role, null), `${m.label} approved as ${role.toLowerCase()}.`);
  }

  protected retire(m: ScoringModel): void {
    if (!confirm(`Retire ${m.label}?`)) return;
    this.run(this.api.retireModel(m.id), 'Model retired.');
  }

  protected loadMonitoring(): void {
    this.api.monitoring().subscribe({
      next: (r) => this.report.set(r),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private run(call: Observable<unknown>, done: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => {
        this.busy.set(false);
        this.message.set(done);
        this.load();
      },
      error: (e: unknown) => {
        this.busy.set(false);
        this.error.set(apiError(e));
      },
    });
  }

  private load(): void {
    this.api.models().subscribe({
      next: (m) => this.models.set(m),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }
}
