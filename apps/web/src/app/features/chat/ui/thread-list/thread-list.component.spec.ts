import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SourceDto } from '../../../../shared/api/generated/sources';
import { ChatThreadListComponent } from './thread-list.component';

const campaignId = '00000000-0000-4000-8000-0000000000aa';
const threadsUrl = `/api/campaigns/${campaignId}/chat/threads`;
const sourcesUrl = `/api/campaigns/${campaignId}/sources`;

describe('ChatThreadListComponent', () => {
  let fixture: ComponentFixture<ChatThreadListComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ChatThreadListComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ChatThreadListComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
  });

  afterEach(() => http.verify());

  it('lists threads with their last activity and names an untitled one', async () => {
    await respond(
      [
        thread('t1', '¿Quién es Mirela?', '2026-12-13T10:00:00Z'),
        thread('t2', null, '2026-12-12T10:00:00Z'),
      ],
      [source('available')],
    );

    const links = [...root().querySelectorAll('ol a')].map((link) => link.textContent?.trim());
    expect(links).toEqual(['¿Quién es Mirela?', 'Nueva conversación']);
    expect(root().querySelector('ol a')?.getAttribute('href')).toBe(
      `/campaigns/${campaignId}/chat/t1`,
    );
    expect(text()).toContain('2 conversaciones');
    expect(text()).toContain('13 dic 2026');
    expect(text()).not.toContain('Añade fuentes');
  });

  it('links to Sources when the campaign has no notes', async () => {
    await respond([], []);

    expect(text()).toContain('Añade fuentes para consultar esta campaña.');
    expect(text()).toContain('Aún no hay conversaciones en esta campaña.');
  });

  it('says when some notes are not available yet', async () => {
    await respond([], [source('available'), source('unavailable')]);

    expect(text()).toContain('las respuestas usan solo las disponibles');
  });

  it('says when no note is available yet', async () => {
    await respond([], [source('unavailable')]);

    expect(text()).toContain('Ninguna fuente está disponible todavía.');
  });

  it('offers to retry when the threads cannot be loaded', async () => {
    await respond(null, [], 500);

    expect(text()).toContain('No se pudieron cargar las conversaciones.');
    expect(root().querySelector('button')?.textContent).toContain('Reintentar');
  });

  async function respond(
    threads: unknown[] | null,
    sources: SourceDto[],
    status = 200,
  ): Promise<void> {
    fixture.detectChanges();
    await vi.waitFor(() => {
      http.expectOne(sourcesUrl).flush(sources);
    });
    const request = http.expectOne(threadsUrl);
    if (status === 200) {
      request.flush({ threads });
    } else {
      request.flush(null, { status, statusText: 'Server Error' });
    }
    await settle();
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 3; i++) {
      await new Promise((resolve) => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
    }
  }

  function root(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function text(): string {
    return root().textContent ?? '';
  }
});

function thread(id: string, title: string | null, lastActivityAt: string) {
  return { id, campaignId, title, createdAt: lastActivityAt, lastActivityAt };
}

function source(availability: SourceDto['availability']): SourceDto {
  return {
    id: crypto.randomUUID(),
    campaignId,
    title: 'Sesión 1',
    origin: 'paste',
    category: null,
    knowledgeStatus: 'occurred',
    sessionNumber: 1,
    availability,
    lastPublishedAt: availability === 'available' ? '2026-12-13T10:00:00Z' : null,
    processing: null,
    semanticIndex: null,
    createdAt: '2026-12-13T10:00:00Z',
    updatedAt: '2026-12-13T10:00:00Z',
  };
}
