using InventoryMvcApp.Data;
using InventoryMvcApp.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace InventoryMvcApp.Controllers;

public class BorrowRecordsController : Controller
{
    private const string StockChanged = "The stock or record changed while saving. Please review and try again.";

    private readonly ApplicationDbContext _context;

    public BorrowRecordsController(ApplicationDbContext context) => _context = context;

    public async Task<IActionResult> Index() =>
        View(await _context.BorrowRecords
            .Include(r => r.Borrower)
            .Include(r => r.Equipment)
            .OrderBy(r => r.IsReturned)
            .ThenByDescending(r => r.BorrowDate)
            .ThenByDescending(r => r.Id)
            .ToListAsync());

    private async Task ValidateBorrowerAsync(int borrowerId)
    {
        if (!await _context.Borrowers.AnyAsync(b => b.Id == borrowerId))
        {
            ModelState.AddModelError(nameof(BorrowRecord.BorrowerId), "Please select a borrower.");
        }
    }

    private async Task LoadListsAsync(BorrowRecord? record = null)
    {
        var borrowers = await _context.Borrowers.AsNoTracking().OrderBy(b => b.FullName).ToListAsync();
        var equipments = await _context.Equipments.AsNoTracking().OrderBy(e => e.AssetTag).ToListAsync();

        ViewData["Borrowers"] = new SelectList(
            borrowers.Select(b => new { b.Id, Label = $"{b.FullName} ({b.IdNumber})" }),
            "Id", "Label", record?.BorrowerId);

        ViewData["Equipments"] = new SelectList(
            equipments.Select(e => new
            {
                e.Id,
                Label = $"{e.AssetTag} - {e.ItemName} ({e.AvailableStock} available{(e.IsOperational ? "" : ", Under Repair")})"
            }),
            "Id", "Label", record?.EquipmentId);
    }

    public async Task<IActionResult> Create()
    {
        await LoadListsAsync();
        return View(new BorrowRecord { Quantity = 1, BorrowDate = DateTime.Today });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind("BorrowerId,EquipmentId,Quantity,BorrowDate")] BorrowRecord borrowRecord)
    {
        await ValidateBorrowerAsync(borrowRecord.BorrowerId);
        var equipment = await _context.Equipments.FindAsync(borrowRecord.EquipmentId);

        if (equipment is null)
        {
            ModelState.AddModelError(nameof(BorrowRecord.EquipmentId), "Please select an equipment item.");
        }
        else
        {
            if (!equipment.IsOperational)
            {
                ModelState.AddModelError(nameof(BorrowRecord.EquipmentId),
                    $"{equipment.ItemName} is Under Repair and cannot be borrowed.");
            }

            if (borrowRecord.Quantity <= 0 || equipment.AvailableStock < borrowRecord.Quantity)
            {
                ModelState.AddModelError(nameof(BorrowRecord.Quantity),
                    $"Enter a quantity of at least 1. Units available: {equipment.AvailableStock}.");
            }
        }

        if (ModelState.IsValid && equipment is not null)
        {
            borrowRecord.IsReturned = false;
            equipment.AvailableStock -= borrowRecord.Quantity;
            _context.Add(borrowRecord);
            try
            {
                // One SaveChanges call, so the insert and the deduction share a transaction.
                await _context.SaveChangesAsync();
                TempData["Success"] = $"Borrowed {borrowRecord.Quantity} unit(s) of {equipment.ItemName}.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                ModelState.AddModelError(string.Empty, StockChanged);
                _context.ChangeTracker.Clear();
            }
        }

        await LoadListsAsync(borrowRecord);
        return View(borrowRecord);
    }
    
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Return(int id)
    {
        var borrowRecord = await _context.BorrowRecords
            .Include(r => r.Equipment)
            .FirstOrDefaultAsync(r => r.Id == id);
        if (borrowRecord?.Equipment is null) return NotFound();

        if (!borrowRecord.IsReturned)
        {
            var equipment = borrowRecord.Equipment;
            borrowRecord.IsReturned = true;
            equipment.AvailableStock = Math.Min(equipment.TotalQuantity, equipment.AvailableStock + borrowRecord.Quantity);
            try
            {
                await _context.SaveChangesAsync();
                TempData["Success"] = $"Returned {borrowRecord.Quantity} unit(s) of {equipment.ItemName}.";
            }
            catch (DbUpdateConcurrencyException)
            {
                TempData["Error"] = StockChanged;
            }
        }
        else
        {
            TempData["Error"] = "This record was already returned.";
        }

        return RedirectToAction(nameof(Index));
    }

        private Task<BorrowRecord?> FindAsync(int id) =>
        _context.BorrowRecords
            .Include(r => r.Borrower)
            .Include(r => r.Equipment)
            .FirstOrDefaultAsync(r => r.Id == id);

    public async Task<IActionResult> Details(int id)
    {
        var record = await FindAsync(id);
        return record is null ? NotFound() : View(record);
    }

        public async Task<IActionResult> Edit(int id)
    {
        var record = await _context.BorrowRecords.FindAsync(id);
        if (record is null) return NotFound();

        await LoadListsAsync(record);
        return View(record);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, [Bind("Id,BorrowerId,EquipmentId,Quantity,BorrowDate")] BorrowRecord input)
    {
        if (id != input.Id) return NotFound();
        var record = await _context.BorrowRecords.Include(r => r.Equipment).FirstOrDefaultAsync(r => r.Id == id);
        if (record?.Equipment is null) return NotFound();

        input.IsReturned = record.IsReturned;
        await ValidateBorrowerAsync(input.BorrowerId);

        var oldEquipment = record.Equipment;
        var newEquipment = await _context.Equipments.FindAsync(input.EquipmentId);
        var sameEquipment = input.EquipmentId == record.EquipmentId;
        var stockAffected = !sameEquipment || input.Quantity != record.Quantity;

        if (newEquipment is null)
        {
            ModelState.AddModelError(nameof(BorrowRecord.EquipmentId), "Please select an equipment item.");
        }
        else if (record.IsReturned && stockAffected)
        {
            ModelState.AddModelError(string.Empty, "Equipment and quantity cannot be changed on a returned record.");
        }
        else if (stockAffected)
        {
            if (!newEquipment.IsOperational && (!sameEquipment || input.Quantity > record.Quantity))
            {
                ModelState.AddModelError(nameof(BorrowRecord.EquipmentId),
                    $"{newEquipment.ItemName} is Under Repair and cannot be borrowed.");
            }

            var available = newEquipment.AvailableStock + (sameEquipment ? record.Quantity : 0);
            if (input.Quantity <= 0 || available < input.Quantity)
            {
                ModelState.AddModelError(nameof(BorrowRecord.Quantity),
                    $"Enter a quantity of at least 1. Units available: {available}.");
            }
        }

        if (ModelState.IsValid && newEquipment is not null)
        {
            if (stockAffected)
            {
                oldEquipment.AvailableStock = Math.Min(oldEquipment.TotalQuantity, oldEquipment.AvailableStock + record.Quantity);
                newEquipment.AvailableStock -= input.Quantity;
            }

            record.BorrowerId = input.BorrowerId;
            record.EquipmentId = input.EquipmentId;
            record.Quantity = input.Quantity;
            record.BorrowDate = input.BorrowDate;
            try
            {
                await _context.SaveChangesAsync();
                TempData["Success"] = "Borrow record updated.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                ModelState.AddModelError(string.Empty, StockChanged);
                _context.ChangeTracker.Clear();
            }
        }

        await LoadListsAsync(input);
        return View(input);
    }

        public async Task<IActionResult> Delete(int id)
    {
        var record = await FindAsync(id);
        return record is null ? NotFound() : View(record);
    }

    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var record = await FindAsync(id);
        if (record?.Equipment is null) return NotFound();

        if (!record.IsReturned)
        {
            var equipment = record.Equipment;
            equipment.AvailableStock = Math.Min(equipment.TotalQuantity, equipment.AvailableStock + record.Quantity);
        }

        _context.Remove(record);
        try
        {
            await _context.SaveChangesAsync();
            TempData["Success"] = "Borrow record deleted.";
        }
        catch (DbUpdateConcurrencyException)
        {
            TempData["Error"] = StockChanged;
        }

        return RedirectToAction(nameof(Index));
    }
}