import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SourceSearchResultDto } from '../../../../shared/api/generated/sources';
import { SourceSearchComponent } from './source-search.component';

const campaignId = '00000000-0000-0000-0000-0000000000aa';
const searchUrl = `/api/campaigns/${campaignId}/sources/search`;

describe('SourceSearchComponent', () => {
  let fixture: ComponentFixture<SourceSearchComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SourceSearchComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(SourceSearchComponent);
    fixture.componentRef.setInput('campaignId', campaignId);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('sends one search after typing stops and lists each fragment with its locator', async () => {
    type('Mi');
    type('Mirela ');

    const request = await expectSearch();
    expect(request.request.params.get('q')).toBe('Mirela');
    request.flush({ results: [result()] });
    await settle();

    const link = element<HTMLAnchorElement>('ol a');
    expect(link.textContent).toContain('Sesión 2');
    expect(link.getAttribute('href')).toBe(
      `/campaigns/${campaignId}/sources/${result().sourceId}?lines=5-7&chunk=00000000-0000-0000-0000-000000000c01&q=Mirela`,
    );
    expect(text()).toContain('Sesión 2 › El río, líneas 5–7');
    expect(text()).toContain('Tomás cobra tres monedas.');
    expect(element('[role="status"][aria-live]').textContent).toContain('1 fragmento encontrado.');
  });

  it('says when nothing matches', async () => {
    type('dragón');
    (await expectSearch()).flush({ results: [] });
    await settle();

    expect(text()).toContain('Ningún fragmento coincide con «dragón».');
  });

  it('shows a failure with a way to search again', async () => {
    type('faro');
    (await expectSearch()).flush(null, { status: 0, statusText: 'Unknown Error' });
    await settle();

    expect(element('[role="alert"]').textContent).toContain('Sin conexión con el servidor.');
    click('Volver a buscar');
    (await expectSearch()).flush({ results: [] });
    await settle();
    expect(text()).toContain('Ningún fragmento coincide');
  });

  it('ignores the answer to an older search', async () => {
    type('faro');
    const older = await expectSearch();
    type('posada');
    await new Promise((resolve) => setTimeout(resolve, 350));
    const newer = http.expectOne((candidate) => candidate.params.get('q') === 'posada');
    newer.flush({ results: [] });
    older.flush({ results: [result()] });
    await settle();

    expect(text()).not.toContain('Sesión 2');
    expect(text()).toContain('Ningún fragmento coincide con «posada».');
  });

  it('clears the search and sends nothing for blank text', async () => {
    type('faro');
    (await expectSearch()).flush({ results: [] });
    await settle();

    click('Borrar búsqueda');
    await new Promise((resolve) => setTimeout(resolve, 350));
    expect(element<HTMLInputElement>('#source-search').value).toBe('');
    expect(text()).not.toContain('Ningún fragmento');
    http.expectNone(() => true);
  });

  async function expectSearch(): Promise<TestRequest> {
    let request: TestRequest | undefined;
    await vi.waitFor(() => {
      request = http.expectOne((candidate) => candidate.url === searchUrl);
    });
    return request!;
  }

  async function settle(): Promise<void> {
    for (let i = 0; i < 3; i++) {
      await new Promise((resolve) => setTimeout(resolve));
      fixture.detectChanges();
      await fixture.whenStable();
    }
  }

  function type(value: string): void {
    const field = element<HTMLInputElement>('#source-search');
    field.value = value;
    field.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function click(label: string): void {
    const button = [...(fixture.nativeElement as HTMLElement).querySelectorAll('button')].find(
      (candidate) => candidate.textContent?.trim() === label,
    );
    if (!button) {
      throw new Error(`No button ${label}`);
    }
    button.click();
    fixture.detectChanges();
  }

  function element<T extends Element = HTMLElement>(selector: string): T {
    const found = (fixture.nativeElement as HTMLElement).querySelector<T>(selector);
    if (!found) {
      throw new Error(`No element for ${selector}`);
    }
    return found;
  }

  function text(): string {
    return (fixture.nativeElement as HTMLElement).textContent ?? '';
  }
});

function result(): SourceSearchResultDto {
  return {
    sourceId: '00000000-0000-0000-0000-000000000001',
    sourceTitle: 'Sesión 2',
    chunkId: '00000000-0000-0000-0000-000000000c01',
    headingPath: ['Sesión 2', 'El río'],
    startLine: 5,
    endLine: 7,
    text: 'Tomás cobra tres monedas.',
  };
}
