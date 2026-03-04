using HospiceToolsChallenge.Application.Models.Patients;
using HospiceToolsChallenge.Application.Repositories;
using HospiceToolsChallenge.Domain.Entities;
using HospiceToolsChallenge.Domain.Entities.Statistics;
using HospiceToolsChallenge.Domain.Enums;
using HospiceToolsChallenge.Domain.Filters;
using HospiceToolsChallenge.Domain.Pagination;
using HospiceToolsChallenge.Infra.Extensions;
using HospiceToolsChallenge.Infra.Persistence;
using HospiceToolsChallenge.Infra.Persistence.Models.Extensions;
using Microsoft.EntityFrameworkCore;

namespace HospiceToolsChallenge.Infra.Repositories
{
    public class PatientRepository(DatabaseContext dbContext) : IPatientRepository
    {
        public async Task AddAsync(Patient patient, CancellationToken cancellationToken)
        {
            var entity = patient.MapToDb();
            await dbContext.PatientDb.AddAsync(entity, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        public async Task<PaginatedResult<Patient>> ListPaginatedAsync(PaginatedFilter<PatientFilter> filter, CancellationToken cancellationToken)
        {
            var patientNameFilter = filter.Filter.PatientName;
            return await dbContext.PatientDb
                .Where(x => patientNameFilter == null ||
                    (x.FirstName + " " + x.LastName).ToUpper().Contains(patientNameFilter.ToUpper()))
                .OrderBy(x => x.FirstName.ToUpper())
                    .ThenBy(x => x.LastName.ToUpper())
                .Include(x => x.FavoriteColor)
                .Select(x => x.MapToEntity())
                .ToPagedResultAsync(filter, cancellationToken);
        }

        public async Task UpdateAsync(Guid id, UpdatePatientDto model, CancellationToken cancellationToken)
        {
            var gender = model.Gender?.ToString();
            await dbContext.PatientDb
                .Where(x => x.Id == id)
                .ExecuteUpdateAsync(patient =>
                    patient
                        .SetProperty(x => x.FirstName, model.FirstName)
                        .SetProperty(x => x.LastName, model.LastName)
                        .SetProperty(x => x.Age, model.Age)
                        .SetProperty(x => x.FavoriteColorId, model.FavoriteColorId)
                        .SetProperty(x => x.Gender, gender)
                        .SetProperty(x => x.UpdatedAt, DateTime.UtcNow)
                    , cancellationToken
                );
        }

        public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
        {
            await dbContext.PatientDb
                .Where(x => x.Id == id)
                .ExecuteDeleteAsync(cancellationToken);
        }

        public async Task<PatientStatistics> GetPatientStatisticsAsync(CancellationToken cancellationToken) {
            var counts = await dbContext.PatientDb
                .GroupBy(p => 1)
                .Select(g => new {
                    TotalCount = g.Count(),
                    MaleCount = g.Count(p => p.Gender == GenderEnum.Male.ToString()),
                    FemaleCount = g.Count(p => p.Gender == GenderEnum.Female.ToString()),
                    WithColorCount = g.Count(p => p.FavoriteColor != null),
                    WithoutColorCount = g.Count(p => p.FavoriteColor == null)
                })
                .FirstOrDefaultAsync(cancellationToken);

            var countByColor = await GetPatientsCountByColorAsync(cancellationToken);
            var countByColorAndGender = await GetPatientsCountByColorAndGenderAsync(cancellationToken);
            var countByAgeRange = await GetFavoriteColorCountByAgeRangeAsync(cancellationToken);


            return new PatientStatistics {
                PatientsCount = counts?.TotalCount ?? 0,
                MaleCount = counts?.MaleCount ?? 0,
                FemaleCount = counts?.FemaleCount ?? 0,
                PatientsWithColorCount = counts?.WithColorCount ?? 0,
                PatientsWithNoColorsCount = counts?.WithoutColorCount ?? 0,
                PatientsCountByColor = countByColor,
                PatientsCountByColorAndGender = countByColorAndGender,
                FavoriteColorPatientsCountByAgeRange = countByAgeRange
            };
        }

        private async Task<PatientCountByColor[]> GetPatientsCountByColorAsync(CancellationToken cancellationToken) {
            return await dbContext.PatientDb
                .Where(p => p.FavoriteColor != null)
                .GroupBy(p => new
                {
                    p.FavoriteColor.Id,
                    p.FavoriteColor.HexCode,
                    p.FavoriteColor.Name
                })
                .Select(g => new PatientCountByColor
                {
                    Color = new Color {
                        Id = g.Key.Id,
                        HexCode = g.Key.HexCode,
                        Name = g.Key.Name
                    },
                    PatientsCount = g.Count()
                })
                .OrderByDescending(x => x.PatientsCount)
                .ToArrayAsync(cancellationToken);
        }

        private async Task<PatientCountByColorAndGender[]> GetPatientsCountByColorAndGenderAsync(CancellationToken cancellationToken) {
            return await dbContext.PatientDb
                .Where(p => p.FavoriteColor != null && p.Gender != null)
                .GroupBy(p => new {
                    p.Gender,
                    p.FavoriteColor.Id,
                    p.FavoriteColor.HexCode,
                    p.FavoriteColor.Name
                })
                .Select(g => new PatientCountByColorAndGender {
                    Color = new Color {
                        Id = g.Key.Id,
                        HexCode = g.Key.HexCode,
                        Name = g.Key.Name
                    },
                    PatientsCount = g.Count(),
                    Gender = Enum.Parse<GenderEnum>(g.Key.Gender)
                })
                .OrderByDescending(x => x.PatientsCount)
                .ToArrayAsync(cancellationToken);
        }

        private async Task<PatientFavoriteColorCountByAgeRange[]> GetFavoriteColorCountByAgeRangeAsync(
            CancellationToken cancellationToken) {
            var ageRanges = PatientStatistics.GetAllAgeRanges();

            var results = await dbContext.PatientDb
                .Where(p => p.FavoriteColor != null)
                .GroupBy(p => new {
                    p.Age,
                    p.FavoriteColor.Id,
                    p.FavoriteColor.Name,
                    p.FavoriteColor.HexCode
                })
                .Select(g => new {
                    g.Key.Age,
                    g.Key.Id,
                    ColorName = g.Key.Name,
                    g.Key.HexCode,
                    Count = g.Count()
                })
                .ToListAsync(cancellationToken);

            return results
                .Select(r => new {
                    AgeRange = ageRanges.FirstOrDefault(ageRange => r.Age >= ageRange.From && (ageRange.To == null || r.Age <= ageRange.To)),
                    r.Id,
                    r.ColorName,
                    r.HexCode,
                    r.Count
                })
                .Where(x => x.AgeRange != null)
                .GroupBy(x => new { x.AgeRange, x.Id, x.ColorName, x.HexCode })
                .Select(g => new PatientFavoriteColorCountByAgeRange {
                    PatientsCount = g.Sum(x => x.Count),
                    AgeRange = g.Key.AgeRange,
                    FavoriteColor = new Color { Id = g.Key.Id, Name = g.Key.ColorName, HexCode = g.Key.HexCode }
                })
                .OrderBy(x => x.AgeRange.From)
                .ThenByDescending(x => x.PatientsCount)
                .ToArray();
        }
    }
}
