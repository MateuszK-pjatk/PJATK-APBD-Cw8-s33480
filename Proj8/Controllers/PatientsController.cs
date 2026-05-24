using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Proj8.Models;
using Proj8.DTOs;
using Proj8.Exceptions;

namespace Proj8.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PatientsController : ControllerBase
    {
        private readonly HospitalDbContext _context;

        public PatientsController(HospitalDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> GetPatients([FromQuery] string? search)
        {
            var query = _context.Patients
                .Include(p => p.Admissions)
                    .ThenInclude(a => a.Ward)
                .Include(p => p.BedAssignments)
                    .ThenInclude(ba => ba.Bed)
                        .ThenInclude(b => b.BedType)
                .Include(p => p.BedAssignments)
                    .ThenInclude(ba => ba.Bed)
                        .ThenInclude(b => b.Room)
                            .ThenInclude(r => r.Ward)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var searchTerm = $"%{search}%";
                query = query.Where(p => 
                    EF.Functions.Like(p.FirstName, searchTerm) || 
                    EF.Functions.Like(p.LastName, searchTerm));
            }

            var patients = await query.Select(p => new
            {
                pesel = p.Pesel,
                firstName = p.FirstName,
                lastName = p.LastName,
                age = p.Age,
                sex = p.Sex ? "Male" : "Female",
                admissions = p.Admissions.Select(a => new
                {
                    id = a.Id,
                    admissionDate = a.AdmissionDate,
                    dischargeDate = a.DischargeDate,
                    ward = new
                    {
                        id = a.WardId,
                        name = a.Ward.Name,
                        description = a.Ward.Description
                    }
                }),
                bedAssignments = p.BedAssignments.Select(ba => new
                {
                    id = ba.Id,
                    from = ba.From,
                    to = ba.To,
                    bed = new
                    {
                        id = ba.BedId,
                        bedType = new
                        {
                            id = ba.Bed.BedType.Id,
                            name = ba.Bed.BedType.Name,
                            description = ba.Bed.BedType.Description
                        },
                        room = new
                        {
                            id = ba.Bed.Room.Id,
                            hasTv = ba.Bed.Room.HasTv,
                            ward = new
                            {
                                id = ba.Bed.Room.Ward.Id,
                                name = ba.Bed.Room.Ward.Name,
                                description = ba.Bed.Room.Ward.Description
                            }
                        }
                    }
                })
            }).ToListAsync();

            return Ok(patients);
        }
        
        [HttpPost("{pesel}/bedassignments")]
        public async Task<IActionResult> AddBedAssignment(string pesel, [FromBody] BedAssignmentRequestDto request)
        {
            var patientExists = await _context.Patients.AnyAsync(p => p.Pesel == pesel);
            if (!patientExists)
            {
                throw new NotFoundException($"Pacjent o numerze PESEL {pesel} nie istnieje w bazie.");
            }
            
            var availableBed = await _context.Beds
                .Include(b => b.BedType)
                .Include(b => b.Room)
                    .ThenInclude(r => r.Ward)
                .Where(b => b.BedType.Name == request.BedType && b.Room.Ward.Name == request.Ward)
                .FirstOrDefaultAsync(b => !b.BedAssignments.Any(ba => 
                    (request.To == null || ba.From < request.To) 
                    &&
                    (ba.To == null || ba.To > request.From)
                ));
            
            if (availableBed == null)
            {
                throw new NotFoundException($"Brak wolnego łóżka typu '{request.BedType}' na oddziale '{request.Ward}' w terminie od {request.From:yyyy-MM-dd} do {(request.To.HasValue ? request.To.Value.ToString("yyyy-MM-dd") : "bezterminowo")}.");
            }
            
            var newAssignment = new BedAssignment
            {
                PatientPesel = pesel,
                BedId = availableBed.Id,
                From = request.From,
                To = request.To
            };

            _context.BedAssignments.Add(newAssignment);
            await _context.SaveChangesAsync();
            
            return StatusCode(StatusCodes.Status201Created, new
            {
                newAssignment.Id,
                newAssignment.PatientPesel,
                newAssignment.BedId,
                newAssignment.From,
                newAssignment.To
            });
        }
    }
}