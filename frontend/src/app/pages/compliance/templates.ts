import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { humanize, today } from '../../core/format';
import { ClauseHit, DocumentTemplate, TEMPLATE_TYPES, TemplateFieldsResponse, TemplateType } from '../../core/models';
import { Badge } from '../../shared/badge';

@Component({
  selector: 'app-templates',
  imports: [ReactiveFormsModule, DatePipe, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Document templates</h1>
        <span class="sub">Quotation, agreement and reasons letter text. A change is a new version that a second person approves.</span>
      </div>

      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      <div class="card table-wrap">
        @if (templates().length === 0) {
          <div class="empty">{{ loading() ? 'Loading…' : 'No templates.' }}</div>
        } @else {
          <table class="table">
            <thead><tr><th>Template</th><th>Status</th><th>Effective</th><th>Legal review</th><th>Wording flags</th><th></th></tr></thead>
            <tbody>
              @for (t of templates(); track t.id) {
                <tr>
                  <td>{{ label(t.type) }} ({{ t.language }}) v{{ t.version }}<div class="muted">{{ t.name }} by {{ t.createdBy }}</div></td>
                  <td><app-badge [value]="t.status" /></td>
                  <td class="nowrap">{{ t.effectiveFrom ?? '—' }}</td>
                  <td class="nowrap">
                    @if (t.reviewedAt) { {{ t.reviewedAt | date: 'mediumDate' }} by {{ t.reviewedBy }}<div class="muted">next due {{ t.reviewDue }}</div> } @else { — }
                    @if (t.reviewOverdue) { <div><span class="badge bad">Review overdue</span></div> }
                  </td>
                  <td>
                    @if (t.clauseHits.length) { <span class="badge bad">{{ t.clauseHits.length }} flag(s)</span> } @else { <span class="muted">none</span> }
                  </td>
                  <td class="right nowrap">
                    <button class="btn sm" type="button" (click)="toggle(t)">{{ openId() === t.id ? 'Hide' : 'View' }}</button>
                    @if (auth.canManageCompliance() && t.status === 'Draft') {
                      <button class="btn sm good" type="button" (click)="startApprove(t)">Approve</button>
                    }
                    @if (auth.canManageCompliance() && t.status !== 'Retired') {
                      <button class="btn sm danger" type="button" (click)="retire(t)">Retire</button>
                    }
                  </td>
                </tr>
                @if (openId() === t.id) {
                  <tr>
                    <td colspan="6">
                      @for (h of t.clauseHits; track h.ruleId) {
                        <div class="alert error">{{ h.description }}: "{{ h.match }}"</div>
                      }
                      <pre class="document">{{ t.body }}</pre>
                    </td>
                  </tr>
                }
                @if (approving()?.id === t.id) {
                  <tr>
                    <td colspan="6">
                      <form [formGroup]="approveForm" (ngSubmit)="approve(t)">
                        <h3>Plain language review</h3>
                        @for (item of checklist(); track item; let i = $index) {
                          <label class="option"><input type="checkbox" [checked]="checked()[i]" (change)="tick(i, $any($event.target).checked)" /> {{ item }}</label>
                        }
                        <div class="form-grid">
                          <div class="field"><label for="eff">Effective from</label><input id="eff" type="date" formControlName="effectiveFrom" /></div>
                          <div class="field"><label for="note">Review note</label><input id="note" formControlName="note" /></div>
                        </div>
                        <p class="muted">Approval compares the text with the current gazetted form, and is refused if the wording may be unlawful.</p>
                        <div class="actions">
                          <button class="btn primary" type="submit" [disabled]="busy()">Approve this version</button>
                          <button class="btn" type="button" (click)="approving.set(null)">Cancel</button>
                        </div>
                      </form>
                    </td>
                  </tr>
                }
              }
            </tbody>
          </table>
        }
      </div>

      @if (auth.canManageCompliance()) {
        <form class="card mt" [formGroup]="form" (ngSubmit)="create()">
          <h2>New version</h2>
          <div class="form-grid">
            <div class="field">
              <label for="type">Type</label>
              <select id="type" formControlName="type">@for (t of types; track t) { <option [value]="t">{{ label(t) }}</option> }</select>
            </div>
            <div class="field"><label for="lang">Language</label><input id="lang" formControlName="language" /></div>
            <div class="field"><label for="tname">Name</label><input id="tname" formControlName="name" /></div>
            <div class="field wide">
              <label for="body">Text</label>
              <textarea id="body" rows="14" formControlName="body"></textarea>
              <span class="hint">Use merge fields written like {{ '{{' }}LenderName{{ '}}' }}. Required for this type: {{ required() }}.</span>
              @if (optional()) { <span class="hint">Optional: {{ optional() }}.</span> }
            </div>
          </div>
          <div class="actions">
            <button class="btn" type="button" (click)="useDefault()">Start from the current text</button>
            <button class="btn primary" type="submit" [disabled]="busy()">Save as a draft</button>
          </div>
        </form>
      }

      <div class="card mt">
        <h2>Check any other document</h2>
        <p class="muted">The same unlawful-wording check applies to any supplementary form the company asks a consumer to sign.</p>
        <textarea rows="4" [formControl]="screenText" placeholder="Paste the wording here"></textarea>
        <div class="actions"><button class="btn" type="button" (click)="screen()">Check the wording</button></div>
        @if (screened(); as hits) {
          @if (hits.length === 0) { <div class="alert success mt">No prohibited wording found. A legal reviewer must still approve it.</div> }
          @for (h of hits; track h.ruleId) { <div class="alert error mt">{{ h.description }}: "{{ h.match }}"</div> }
        }
      </div>
    </div>
  `,
})
export class TemplatesPage implements OnInit {
  private readonly api = inject(Api);
  private readonly fb = inject(FormBuilder).nonNullable;
  protected readonly auth = inject(AuthService);

  protected readonly types = TEMPLATE_TYPES;
  protected readonly templates = signal<DocumentTemplate[]>([]);
  protected readonly fields = signal<TemplateFieldsResponse | null>(null);
  protected readonly openId = signal<number | null>(null);
  protected readonly approving = signal<DocumentTemplate | null>(null);
  protected readonly checked = signal<boolean[]>([]);
  protected readonly screened = signal<ClauseHit[] | null>(null);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  protected readonly form = this.fb.group({
    type: ['Quotation' as TemplateType],
    language: ['en', Validators.required],
    name: ['', Validators.required],
    body: ['', Validators.required],
  });
  protected readonly approveForm = this.fb.group({ effectiveFrom: [today(), Validators.required], note: [''] });
  protected readonly screenText = this.fb.control('');

  ngOnInit(): void {
    this.load();
    this.api.templateFields().subscribe((f) => this.fields.set(f));
  }

  protected label(value: string): string {
    return humanize(value);
  }

  protected checklist(): string[] {
    return this.fields()?.plainLanguageChecklist ?? [];
  }

  protected required(): string {
    const info = this.fields()?.types.find((t) => t.type === this.form.value.type);
    return (info?.required ?? []).join(', ');
  }

  protected optional(): string {
    const info = this.fields()?.types.find((t) => t.type === this.form.value.type);
    return (info?.optional ?? []).join(', ');
  }

  protected toggle(t: DocumentTemplate): void {
    this.openId.set(this.openId() === t.id ? null : t.id);
  }

  protected startApprove(t: DocumentTemplate): void {
    this.checked.set(this.checklist().map(() => false));
    this.approving.set(t);
  }

  protected tick(index: number, value: boolean): void {
    this.checked.update((c) => c.map((x, i) => (i === index ? value : x)));
  }

  protected useDefault(): void {
    const current = this.templates().find((t) => t.type === this.form.value.type && t.status !== 'Retired');
    if (current) this.form.patchValue({ body: current.body, name: current.name });
  }

  protected create(): void {
    if (this.form.invalid) {
      this.error.set('Give the template a type, language, name and text.');
      return;
    }
    const v = this.form.getRawValue();
    this.run(this.api.createTemplate({ type: v.type, language: v.language.trim(), name: v.name.trim(), body: v.body }), 'Draft saved. It needs approval by a different person.');
  }

  protected approve(t: DocumentTemplate): void {
    const v = this.approveForm.getRawValue();
    this.run(this.api.approveTemplate(t.id, this.checked(), v.effectiveFrom, v.note.trim() || null), 'Template approved.');
    this.approving.set(null);
  }

  protected retire(t: DocumentTemplate): void {
    if (!confirm('Retire this version?')) return;
    this.run(this.api.retireTemplate(t.id), 'Template retired.');
  }

  protected screen(): void {
    this.api.screenText(this.screenText.value).subscribe({
      next: (hits) => this.screened.set(hits),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private run(call: { subscribe: (o: { next: () => void; error: (e: unknown) => void }) => unknown }, done: string): void {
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
    this.api.templates().subscribe({
      next: (list) => {
        this.templates.set(list);
        this.loading.set(false);
      },
      error: (e: unknown) => {
        this.loading.set(false);
        this.error.set(apiError(e));
      },
    });
  }
}
