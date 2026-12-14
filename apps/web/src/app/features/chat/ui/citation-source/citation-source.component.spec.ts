import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ChatCitationViewDto } from '../../../../shared/api/generated/chat';
import { CitationSourceComponent } from './citation-source.component';

const campaignId = '00000000-0000-4000-8000-0000000000aa';
const citationId = '00000000-0000-4000-8000-0000000000dd';
const sourceId = '00000000-0000-4000-8000-0000000000ee';
const url = `/api/campaigns/${campaignId}/chat/citations/${citationId}`;

describe('CitationSourceComponent', () => {
  let fixture: ComponentFixture<CitationSourceComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CitationSourceComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(CitationSourceComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.componentRef.setInput('citationId', citationId);
    fixture.componentRef.setInput('threadId', 't1');
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('checks the source only when asked, then opens the fragment in it', async () => {
    await settle();
    http.expectNone(url);
    expect(toggle().getAttribute('aria-expanded')).toBe('false');

    await open(view('available', { startLine: 3, endLine: 7, chunkId: 'c1' }));

    expect(toggle().getAttribute('aria-expanded')).toBe('true');
    const link = root().querySelector('a');
    expect(link?.textContent).toContain('Abrir el fragmento en «Sesión 2»');
    expect(link?.getAttribute('href')).toBe(
      `/campaigns/${campaignId}/sources/${sourceId}?lines=3-7&chunk=c1&thread=t1`,
    );
  });

  it('says the source was updated and links to its current version', async () => {
    await open(view('updated', { startLine: 4, endLine: 9, chunkId: 'c2' }));

    expect(text()).toContain('La fuente se actualizó después de esta respuesta');
    const link = root().querySelector('a');
    expect(link?.textContent).toContain('Ver la versión actual');
    expect(link?.getAttribute('href')).toContain('lines=4-9&chunk=c2');
  });

  it('says a removed source is no longer available', async () => {
    await open(view('removed', null));

    expect(text()).toContain('Esta fuente ya no está disponible.');
    expect(root().querySelector('a')).toBeNull();
  });

  it('says when the citation no longer exists', async () => {
    toggle().click();
    fixture.detectChanges();
    await vi.waitFor(() =>
      http
        .expectOne(url)
        .flush({ code: 'chat_citation_not_found' }, { status: 404, statusText: 'Not Found' }),
    );
    await settle();

    expect(text()).toContain('Esta cita ya no existe.');
  });

  it('offers to check again when the check fails', async () => {
    toggle().click();
    fixture.detectChanges();
    await vi.waitFor(() =>
      http.expectOne(url).flush(null, { status: 500, statusText: 'Server Error' }),
    );
    await settle();
    expect(text()).toContain('No se pudo comprobar la fuente.');

    root().querySelector<HTMLButtonElement>('[role="alert"] button')!.click();
    fixture.detectChanges();
    await vi.waitFor(() => http.expectOne(url).flush(view('removed', null)));
    await settle();

    expect(text()).toContain('Esta fuente ya no está disponible.');
  });

  async function open(body: ChatCitationViewDto): Promise<void> {
    toggle().click();
    fixture.detectChanges();
    expect(text()).toContain('Comprobando la fuente…');
    await vi.waitFor(() => http.expectOne(url).flush(body));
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

  function toggle(): HTMLButtonElement {
    return root().querySelector<HTMLButtonElement>('button[aria-controls]')!;
  }

  function text(): string {
    return root().textContent ?? '';
  }
});

function view(
  sourceState: ChatCitationViewDto['sourceState'],
  current: { startLine: number; endLine: number; chunkId: string } | null,
): ChatCitationViewDto {
  return {
    citation: {
      id: citationId,
      number: 1,
      role: 'cited',
      sourceId,
      sourceTitle: 'Sesión 2',
      knowledgeStatus: 'occurred',
      sessionNumber: 2,
      headingPath: ['El río'],
      startLine: 3,
      endLine: 7,
      text: 'Tomás muere en el río.',
    },
    sourceState,
    current: current && { sourceId, ...current },
  };
}
