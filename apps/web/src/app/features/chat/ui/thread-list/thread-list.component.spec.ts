import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { SourceDto } from '../../../../shared/api/generated/sources';
import { ChatDrafts } from '../../state/chat-drafts.service';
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
    expect(root().querySelector('[role="alert"] button')?.textContent).toContain('Reintentar');
  });

  it('starts a conversation: creates its thread and hands the question over to it', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await respond([], [source('available')]);
    type('¿Quién es Mirela?');
    send();

    const create = http.expectOne({ method: 'POST', url: threadsUrl });
    create.flush({ ...thread('t9', null, '2026-12-14T10:00:00Z'), turns: [] });
    await vi.waitFor(() => expect(navigate).toHaveBeenCalled());

    expect(navigate).toHaveBeenCalledWith(['/campaigns', campaignId, 'chat', 't9']);
    const drafts = TestBed.inject(ChatDrafts);
    expect(drafts.read(campaignId, undefined)).toBe('');
    expect(drafts.read(campaignId, 't9')).toBe('¿Quién es Mirela?');
    expect(drafts.takeHandedOver(campaignId, 't9')).toBe('¿Quién es Mirela?');
  });

  it('takes the question back when the new conversation does not open', async () => {
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(false);
    await respond([], [source('available')]);
    type('¿Quién es Mirela?');
    send();

    http
      .expectOne({ method: 'POST', url: threadsUrl })
      .flush({ ...thread('t9', null, '2026-12-14T10:00:00Z'), turns: [] });
    await settle();

    const drafts = TestBed.inject(ChatDrafts);
    expect(drafts.takeHandedOver(campaignId, 't9')).toBeUndefined();
    expect(drafts.read(campaignId, 't9')).toBe('');
    expect(drafts.read(campaignId, undefined)).toBe('¿Quién es Mirela?');
  });

  it('reuses an empty thread left by a question that was not accepted', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await respond([thread('t2', null, '2026-12-12T10:00:00Z')], [source('available')]);
    type('¿Quién es Mirela?');
    send();
    await vi.waitFor(() => expect(navigate).toHaveBeenCalled());

    expect(navigate).toHaveBeenCalledWith(['/campaigns', campaignId, 'chat', 't2']);
    http.expectNone({ method: 'POST', url: threadsUrl });
  });

  it('does not reuse an empty thread that keeps a draft of its own', async () => {
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    TestBed.inject(ChatDrafts).write(campaignId, 't2', 'Pregunta rechazada');
    await respond([thread('t2', null, '2026-12-12T10:00:00Z')], [source('available')]);
    type('¿Quién es Mirela?');
    send();

    http
      .expectOne({ method: 'POST', url: threadsUrl })
      .flush({ ...thread('t9', null, '2026-12-14T10:00:00Z'), turns: [] });
    await settle();

    const drafts = TestBed.inject(ChatDrafts);
    expect(drafts.read(campaignId, 't2')).toBe('Pregunta rechazada');
    expect(drafts.read(campaignId, 't9')).toBe('¿Quién es Mirela?');
  });

  it('keeps the question and says so when the conversation cannot be created', async () => {
    await respond([], [source('available')]);
    type('¿Quién es Mirela?');
    send();

    http.expectOne({ method: 'POST', url: threadsUrl }).flush(null, { status: 0, statusText: '' });
    await settle();

    expect(root().querySelector('#chat-question-error')?.textContent).toContain(
      'Sin conexión con el servidor.',
    );
    expect(question().value).toBe('¿Quién es Mirela?');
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

  function question(): HTMLTextAreaElement {
    return root().querySelector<HTMLTextAreaElement>('#chat-question')!;
  }

  function type(value: string): void {
    question().value = value;
    question().dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function send(): void {
    root().querySelector<HTMLButtonElement>('app-chat-composer button[type="submit"]')!.click();
    fixture.detectChanges();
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
