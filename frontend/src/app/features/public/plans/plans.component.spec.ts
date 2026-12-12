import { CurriculumSubjectDto } from '../../../api/schema';
import { diplomaSubjectNames } from './plans.component';

function subject(partial: Partial<CurriculumSubjectDto> & Pick<CurriculumSubjectDto, 'id' | 'name'>): CurriculumSubjectDto {
  return {
    code: partial.id,
    programType: 'Diploma',
    termNumber: null,
    displayOrder: 0,
    hasSyllabus: false,
    syllabusPdfUrl: null,
    plan: 'Quarterly' as CurriculumSubjectDto['plan'],
    ...partial,
  };
}

describe('plans diplomaSubjectNames (ADR-042)', () => {
  it('keeps only diploma subjects, in catalog order', () => {
    const names = diplomaSubjectNames([
      subject({ id: 'b', name: 'Apocalipsis', displayOrder: 2 }),
      subject({ id: 'q', name: 'Bibliología', programType: 'Quarterly', termNumber: 1, displayOrder: 1 }),
      subject({ id: 'a', name: 'Eclesiología', displayOrder: 1 }),
    ]);

    expect(names).toEqual(['Eclesiología', 'Apocalipsis']);
  });

  it('returns an empty list when the catalog has no diploma subjects', () => {
    expect(diplomaSubjectNames([])).toEqual([]);
  });
});
