import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { MailboxSessionService } from './mailbox-session.service';

export const authGuard: CanActivateFn = () => {
  const session = inject(MailboxSessionService);
  const id = session.mailboxId();
  return id && session.credentialsFor(id) ? true : inject(Router).createUrlTree(['/']);
};
