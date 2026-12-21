import { Component, computed, input } from '@angular/core';
import { humanize } from '../core/format';

const TONES: Record<string, string> = {
  Active: 'good', Approved: 'good', Verified: 'good', Paid: 'good', Settled: 'good', Pass: 'good', Kept: 'good',
  Registered: 'good', Production: 'good', Reported: 'warn',
  Pending: 'warn', Submitted: 'warn', UnderReview: 'warn', Refer: 'warn', PartiallyPaid: 'warn', Open: 'warn',
  Sandbox: 'warn', Applied: 'warn', PendingApproval: 'warn', Confirm: 'warn', ToConfirm: 'warn',
  Declined: 'bad', Rejected: 'bad', Fail: 'bad', Defaulted: 'bad', WrittenOff: 'bad', Broken: 'bad',
  InArrears: 'warn', DefaultNoticeSent: 'warn', UnderDebtReview: 'warn', Restructured: 'warn', SuspendedByCourt: 'warn',
  InEnforcement: 'bad', Terminated: 'bad', Escalated: 'bad', Prescribed: 'bad', Approaching: 'warn', Running: 'neutral',
  Delivered: 'good', Honoured: 'good', Resolved: 'good', Executed: 'good', Upheld: 'good', Cleared: 'good',
  Blocked: 'bad', NotApplied: 'bad', StoppedByRegulator: 'bad', ToBeSet: 'bad',
  Succeeded: 'good', Received: 'good', Retrying: 'warn', NeedsReview: 'warn', Reversed: 'bad', Failed: 'bad',
};

@Component({
  selector: 'app-badge',
  template: `<span [class]="'badge ' + tone()">{{ label() }}</span>`,
})
export class Badge {
  readonly value = input.required<string | null | undefined>();
  protected readonly label = computed(() => humanize(this.value()));
  protected readonly tone = computed(() => TONES[this.value() ?? ''] ?? 'neutral');
}
