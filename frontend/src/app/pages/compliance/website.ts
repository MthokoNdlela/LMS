import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { ContentIssue, SitePageAdminView, SitePageKind, SitePageVersionView } from '../../core/models';
import { Badge } from '../../shared/badge';

const MERGE_FIELDS = ['FirstLoanRate', 'SubsequentLoanRate', 'ServiceFee', 'MinAmount', 'MaxAmount', 'MaxTerm', 'CompanyName', 'RegistrationNumber', 'RegisteredAddress', 'ContactEmail', 'ContactPhone'];

// Staff side of 10.1: write a page, run the content check, send it for approval, and a different person publishes it.
@Component({
  selector: 'app-website-admin',
  imports: [DatePipe, Badge],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>Website content</h1>
        <span class="sub">Every public page is checked, approved by a second person and kept as a version.</span>
      </div>
      @if (error()) { <div class="alert error">{{ error() }}</div> }
      @if (message()) { <div class="alert success">{{ message() }}</div> }

      <div class="card table-wrap">
        <table class="table">
          <thead><tr><th>Page</th><th>Kind</th><th>Published</th><th>Latest</th><th></th></tr></thead>
          <tbody>
            @for (p of pages(); track p.page.id) {
              <tr [class.selected]="selected()?.page?.id === p.page.id">
                <td>{{ p.title || p.page.slug }}<div class="muted">/site/{{ p.page.slug }}</div></td>
                <td>{{ p.page.kind }}</td>
                <td>@if (p.published) { v{{ p.published.version }} <span class="muted">{{ p.published.publishedAt | date: 'mediumDate' }}</span> } @else { <span class="badge warn">Not published</span> }</td>
                <td>@if (p.latest) { v{{ p.latest.version }} <app-badge [value]="p.latest.status" /> }</td>
                <td class="right"><button class="btn sm" type="button" (click)="open(p)">Open</button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>

      @if (selected(); as s) {
        <div class="card mt">
          <h2>{{ s.title }} <span class="muted">/site/{{ s.page.slug }}</span></h2>
          <div class="field wide">
            <label for="title">Title</label>
            <input id="title" #title [value]="draftTitle()" (input)="draftTitle.set(title.value)" />
          </div>
          <div class="field wide">
            <label for="body">Text</label>
            <textarea id="body" #body rows="14" [value]="draftBody()" (input)="draftBody.set(body.value)"></textarea>
            <span class="hint">Use "## " for a heading and "- " for a bullet. Figures must be merge fields: {{ fieldList }}.</span>
          </div>
          <div class="row">
            <button class="btn" type="button" [disabled]="busy()" (click)="check(s.page.kind)">Check the text</button>
            @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
              <button class="btn primary" type="button" [disabled]="busy()" (click)="saveVersion(s.page.id)">Save as a new version</button>
            }
            @if (grade() !== null) { <span class="muted">Reading grade {{ grade() }}</span> }
          </div>
          @if (checked()) {
            @if (issues().length === 0) { <div class="alert success mt">The text passes the content check.</div> }
            @else { <ul class="mt">@for (i of issues(); track i.code + i.message) { <li class="error-text">{{ i.message }}</li> }</ul> }
          }
        </div>

        <div class="card mt table-wrap">
          <h2>Versions</h2>
          <table class="table">
            <thead><tr><th>Version</th><th>Status</th><th>Written by</th><th>Check</th><th></th></tr></thead>
            <tbody>
              @for (v of versions(); track v.version.id) {
                <tr>
                  <td>v{{ v.version.version }}<div class="muted">{{ v.version.createdAt | date: 'medium' }}</div></td>
                  <td><app-badge [value]="v.version.status" />@if (v.version.reviewedBy) { <div class="muted">{{ v.version.reviewedBy }}{{ v.version.reviewNote ? ': ' + v.version.reviewNote : '' }}</div> }</td>
                  <td>{{ v.version.author }}</td>
                  <td>@if (v.issues.length === 0) { <span class="badge good">Passes</span> } @else { <span class="badge bad">{{ v.issues.length }} issue(s)</span> }</td>
                  <td class="right nowrap">
                    <button class="btn sm" type="button" (click)="load(v)">Load into editor</button>
                    @if (auth.hasRole('Administrator', 'ComplianceOfficer')) {
                      @if (v.version.status === 'Draft') { <button class="btn sm" type="button" [disabled]="busy()" (click)="submit(v.version.id)">Send for approval</button> }
                      @if (v.version.status === 'PendingApproval') {
                        <input #note placeholder="Note (needed to reject)" />
                        <button class="btn sm good" type="button" [disabled]="busy()" (click)="decide(v.version.id, true, note.value)">Approve and publish</button>
                        <button class="btn sm danger" type="button" [disabled]="busy()" (click)="decide(v.version.id, false, note.value)">Reject</button>
                      }
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </div>
  `,
})
export class WebsiteAdmin implements OnInit {
  private readonly api = inject(Api);
  protected readonly auth = inject(AuthService);

  protected readonly fieldList = MERGE_FIELDS.map((f) => `{{${f}}}`).join(' ');
  protected readonly pages = signal<SitePageAdminView[]>([]);
  protected readonly selected = signal<SitePageAdminView | null>(null);
  protected readonly versions = signal<SitePageVersionView[]>([]);
  protected readonly draftTitle = signal('');
  protected readonly draftBody = signal('');
  protected readonly issues = signal<ContentIssue[]>([]);
  protected readonly grade = signal<number | null>(null);
  protected readonly checked = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  ngOnInit(): void {
    this.reloadPages();
  }

  private reloadPages(): void {
    this.api.getJson<SitePageAdminView[]>('site-pages').subscribe({ next: (v) => this.pages.set(v), error: (e) => this.error.set(apiError(e)) });
  }

  protected open(p: SitePageAdminView): void {
    this.selected.set(p);
    this.issues.set([]);
    this.checked.set(false);
    this.grade.set(null);
    this.api.getJson<SitePageVersionView[]>(`site-pages/${p.page.id}/versions`).subscribe({
      next: (v) => {
        this.versions.set(v);
        if (v[0]) this.load(v[0]);
      },
      error: (e) => this.error.set(apiError(e)),
    });
  }

  protected load(v: SitePageVersionView): void {
    this.draftTitle.set(v.version.title);
    this.draftBody.set(v.version.body);
  }

  protected check(kind: SitePageKind): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<{ passes: boolean; readingGrade: number; issues: ContentIssue[] }>('site-pages/check', { title: this.draftTitle(), body: this.draftBody(), kind }).subscribe({
      next: (r) => { this.busy.set(false); this.issues.set(r.issues); this.grade.set(r.readingGrade); this.checked.set(true); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected saveVersion(pageId: number): void {
    this.act(this.api.postJson(`site-pages/${pageId}/versions`, { title: this.draftTitle(), body: this.draftBody() }), 'Saved as a new draft version. Send it for approval when it is ready.');
  }

  protected submit(versionId: number): void {
    this.act(this.api.postJson(`site-pages/versions/${versionId}/submit`), 'Sent for approval.');
  }

  protected decide(versionId: number, approve: boolean, note: string): void {
    this.act(this.api.postJson(`site-pages/versions/${versionId}/decide`, { approve, note: note || null }), approve ? 'Published.' : 'Rejected.');
  }

  private act<T>(call: Observable<T>, ok: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => {
        this.busy.set(false);
        this.message.set(ok);
        this.reloadPages();
        const s = this.selected();
        if (s) this.api.getJson<SitePageVersionView[]>(`site-pages/${s.page.id}/versions`).subscribe((v) => this.versions.set(v));
      },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
