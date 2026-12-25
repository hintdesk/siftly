import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '../../app.routes';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { AuthService } from '../../core/auth/auth.service';

describe('Foundry settings', () => {
  const apiBaseUrl = '/api';
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        provideHttpClient(withInterceptors([apiInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: apiBaseUrl },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).currentUser.set({
      id: 'user-1', username: 'user', displayName: 'User', roles: ['User'],
    });
  });

  afterEach(() => http.verify());

  it('saves endpoint, deployment and key without displaying the saved key', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/foundry');
    http.expectOne(`${apiBaseUrl}/foundry-settings`).flush({
      endpoint: null, deploymentName: null, hasApiKey: false,
    });
    harness.detectChanges();
    await harness.fixture.whenStable();

    const root = harness.routeNativeElement!;
    const endpoint = root.querySelector<HTMLInputElement>('#foundry-endpoint')!;
    const deployment = root.querySelector<HTMLInputElement>('#foundry-deployment')!;
    const key = root.querySelector<HTMLInputElement>('#foundry-key')!;
    endpoint.value = 'https://resource.services.ai.azure.com';
    endpoint.dispatchEvent(new Event('input'));
    deployment.value = 'decision';
    deployment.dispatchEvent(new Event('input'));
    key.value = 'test-secret';
    key.dispatchEvent(new Event('input'));
    root.querySelector('form')!.dispatchEvent(new Event('submit'));

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const save = http.expectOne(`${apiBaseUrl}/foundry-settings`);
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({
      endpoint: 'https://resource.services.ai.azure.com',
      deploymentName: 'decision',
      apiKey: 'test-secret',
    });
    save.flush({
      endpoint: 'https://resource.services.ai.azure.com',
      deploymentName: 'decision',
      hasApiKey: true,
    });
    harness.detectChanges();
    await harness.fixture.whenStable();
    expect(key.value).toBe('');
    expect(root.textContent).not.toContain('test-secret');
    expect(root.textContent).toContain('saved');
  });

  it('retains the saved key when updating the deployment with the key field empty', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/foundry');
    http.expectOne(`${apiBaseUrl}/foundry-settings`).flush({
      endpoint: 'https://resource.services.ai.azure.com',
      deploymentName: 'old',
      hasApiKey: true,
    });
    harness.detectChanges();
    await harness.fixture.whenStable();
    const root = harness.routeNativeElement!;
    const deployment = root.querySelector<HTMLInputElement>('#foundry-deployment')!;
    deployment.value = 'new';
    deployment.dispatchEvent(new Event('input'));
    root.querySelector('form')!.dispatchEvent(new Event('submit'));

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const save = http.expectOne(`${apiBaseUrl}/foundry-settings`);
    expect(save.request.body.apiKey).toBeNull();
    expect(save.request.body.deploymentName).toBe('new');
    save.flush({
      endpoint: 'https://resource.services.ai.azure.com',
      deploymentName: 'new',
      hasApiKey: true,
    });
  });

  it('tests the entered connection without saving settings', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/foundry');
    http.expectOne(`${apiBaseUrl}/foundry-settings`).flush({
      endpoint: 'https://resource.services.ai.azure.com/api/projects/my-project',
      deploymentName: 'decision',
      hasApiKey: true,
    });
    harness.detectChanges();
    await harness.fixture.whenStable();

    const root = harness.routeNativeElement!;
    root.querySelector<HTMLButtonElement>('#foundry-test-connection')!.click();

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const test = http.expectOne(`${apiBaseUrl}/foundry-settings/test`);
    expect(test.request.method).toBe('POST');
    expect(test.request.body).toEqual({
      endpoint: 'https://resource.services.ai.azure.com/api/projects/my-project',
      deploymentName: 'decision',
      apiKey: null,
    });
    test.flush({ model: 'Microsoft-Decision-1.1' });
    harness.detectChanges();
    await harness.fixture.whenStable();

    expect(root.textContent).toContain('Connection successful');
    http.expectNone(`${apiBaseUrl}/foundry-settings`);
  });
});
