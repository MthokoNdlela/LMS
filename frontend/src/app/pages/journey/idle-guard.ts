import { Component, OnDestroy, OnInit, inject, input, signal } from '@angular/core';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { IdleState, JourneyConfig, idleState, secondsLeft } from '../../core/journey';

// 10.3: signs the person out after a quiet spell, but warns first and lets them carry on. The server's own token
// lifetime still applies.
@Component({
  selector: 'app-idle-guard',
  template: `
    @if (state() === 'warning') {
      <div class="idle-backdrop">
        <div class="idle-dialog card" role="alertdialog" aria-modal="true" aria-labelledby="idle-title" aria-describedby="idle-text">
          <h2 id="idle-title">Are you still there?</h2>
          <p id="idle-text" aria-live="assertive">
            For your safety we will sign you out in <strong>{{ left() }} seconds</strong> because nothing has happened for a while.
            What you have typed is kept on this device.
          </p>
          <div class="actions">
            <button class="btn primary" type="button" (click)="extend()" #stay>Stay signed in</button>
            <button class="btn" type="button" (click)="signOut()">Sign out now</button>
          </div>
        </div>
      </div>
    }
  `,
  styles: `
    .idle-backdrop { position: fixed; inset: 0; background: rgba(15, 25, 40, 0.55); display: grid; place-items: center; z-index: 1000; padding: 16px; }
    .idle-dialog { max-width: 460px; width: 100%; }
    .btn { min-height: 44px; }
  `,
})
export class IdleGuard implements OnInit, OnDestroy {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);

  // Used when the configuration cannot be read.
  readonly minutes = input(15);
  readonly warningSeconds = input(120);

  protected readonly state = signal<IdleState>('active');
  protected readonly left = signal(0);

  private lastActivity = Date.now();
  private timeout = 15;
  private warning = 120;
  private timer: ReturnType<typeof setInterval> | null = null;
  private readonly onActivity = () => {
    // During the warning only the button extends the session, so a stray mouse move does not hide it.
    if (this.state() === 'active') this.lastActivity = Date.now();
  };
  private readonly events = ['pointerdown', 'keydown', 'scroll', 'touchstart'];

  ngOnInit(): void {
    this.timeout = this.minutes();
    this.warning = this.warningSeconds();
    this.api.getJson<JourneyConfig>('journey/config').subscribe({
      next: (c) => { this.timeout = c.sessionTimeoutMinutes; this.warning = c.warningSeconds; },
      error: () => undefined,
    });
    for (const e of this.events) document.addEventListener(e, this.onActivity, { passive: true });
    this.timer = setInterval(() => this.tick(), 1000);
  }

  ngOnDestroy(): void {
    for (const e of this.events) document.removeEventListener(e, this.onActivity);
    if (this.timer) clearInterval(this.timer);
  }

  private tick(): void {
    const now = Date.now();
    const state = idleState(this.lastActivity, now, this.timeout, this.warning);
    this.state.set(state);
    this.left.set(secondsLeft(this.lastActivity, now, this.timeout));
    if (state === 'expired') this.signOut(true);
  }

  protected extend(): void {
    this.lastActivity = Date.now();
    this.state.set('active');
    // A cheap call that fails with 401 if the token has already run out.
    this.api.getJson<JourneyConfig>('journey/config').subscribe({ error: () => undefined });
  }

  protected signOut(remember = false): void {
    if (this.timer) clearInterval(this.timer);
    this.auth.logout(remember);
  }
}
