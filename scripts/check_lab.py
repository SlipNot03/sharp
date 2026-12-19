#!/usr/bin/env python3
"""Независимая проверка требований через CLI и XML; только стандартная библиотека Python."""

import argparse
import copy
import datetime as dt
from decimal import Decimal, InvalidOperation
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
FIXTURE = ROOT / "tests/fixtures/check-organization.xml"
COLLECTIONS = ("Units", "Employees", "Positions", "Assignments")
NUMBERS = {"Id", "ParentId", "UnitId", "EmployeeId", "PositionId", "Version"}
DECIMALS = {"Capacity", "Salary", "Fraction"}
NIL = "{http://www.w3.org/2001/XMLSchema-instance}nil"


def require(condition, message):
    # Не используем assert: запуск python -O не должен отключать проверки.
    if not condition:
        raise AssertionError(message)


def read_xml(path):
    """Нормализация только формата обмена, без расчёта бизнес-результатов."""
    root = ET.parse(path).getroot()
    require(root.tag == "OrganizationData", "Неверный корневой элемент экспорта")
    state = {"Version": int(root.findtext("Version", "-1"))}
    for name in COLLECTIONS:
        collection = root.find(name)
        require(collection is not None, f"В экспорте нет коллекции {name}")
        rows = []
        for element in collection:
            row = {}
            for field in element:
                text = field.text or ""
                if field.get(NIL) == "true":
                    value = None
                elif field.tag in NUMBERS:
                    value = int(text)
                elif field.tag in DECIMALS:
                    value = Decimal(text)
                elif field.tag == "IsManager":
                    require(text in ("true", "false"), "Некорректное логическое значение")
                    value = text == "true"
                else:
                    value = text
                row[field.tag] = value
            require("Id" in row, f"У записи {name} нет ID")
            rows.append(row)
        require(len({row["Id"] for row in rows}) == len(rows), f"Повторяющиеся ID: {name}")
        state[name] = sorted(rows, key=lambda row: row["Id"])
    return state


def equal(expected, actual, message):
    if expected != actual:
        raise AssertionError(f"{message}\nОжидалось: {expected!r}\nПолучено: {actual!r}")


def row(state, collection, identity):
    matches = [item for item in state[collection] if item["Id"] == identity]
    require(len(matches) == 1, f"Ожидалась ровно одна запись {collection}, ID={identity}")
    return matches[0]


def with_new_id(before, after, collection, expected_row):
    """ID генерирует приложение. Все остальные поля задаёт проверка заранее."""
    old_ids = {item["Id"] for item in before[collection]}
    added = [item for item in after[collection] if item["Id"] not in old_ids]
    require(len(added) == 1, f"Должна добавиться одна запись в {collection}, добавлено {len(added)}")
    identity = added[0]["Id"]
    require(identity > 0, "Новый ID должен быть положительным")
    expected = copy.deepcopy(before)
    expected[collection].append({"Id": identity, **expected_row})
    expected[collection].sort(key=lambda item: item["Id"])
    equal(expected, after, f"Неверный результат добавления {collection}")
    return identity


def employee_rows(output):
    rows = []
    for line in output.splitlines():
        parts = [part.strip() for part in line.split("|")]
        if len(parts) == 9 and parts[0].isdigit():
            amount = parts[7].replace(" ", "").replace("\xa0", "").replace("\u202f", "").replace(",", ".")
            rows.append({"id": int(parts[0]), "name": parts[1], "salary": Decimal(amount), "status": parts[8], "department": parts[5]})
    return rows


class Session:
    def __init__(self, directory, app, dotnet):
        self.directory = directory
        self.directory.mkdir()
        self.app = app
        self.dotnet = dotnet
        self.count = 0
        self.today = dt.date.today().isoformat()
        self.env = dict(os.environ, PERSONNEL_DB_PATH=str(directory / "isolated.db"))

    def run(self, lines):
        self.count += 1
        result = subprocess.run(
            [self.dotnet, str(self.app)], input="\n".join(map(str, lines)) + "\n",
            text=True, encoding="utf-8", errors="replace", capture_output=True,
            cwd=self.directory, env=self.env, timeout=20,
        )
        log = self.directory / f"{self.count:02d}-cli.log"
        log.write_text(
            "ВВОД:\n" + "\n".join(map(str, lines)) + "\n\nSTDOUT:\n" + result.stdout
            + "\nSTDERR:\n" + result.stderr + f"\nКОД: {result.returncode}\n", encoding="utf-8",
        )
        equal(0, result.returncode, f"Приложение завершилось аварийно; журнал: {log}")
        return result.stdout

    def seed(self):
        self.run([7, FIXTURE, "да", 0])
        equal(BASE, self.snapshot(), "Импорт подготовленной независимо фикстуры не воспроизводит входные данные")

    def snapshot(self):
        path = self.directory / f"state-{self.count + 1:02d}.xml"
        self.run([8, path, 0])
        require(path.is_file(), f"Экспорт не создал XML: {path}")
        return read_xml(path)

    def search(self, name="", unit="", direction="", position="", status=0, sort=0, descending="нет"):
        return employee_rows(self.run([6, name, unit, direction, position, status, sort, descending, 0]))

    def import_tree(self, tree):
        path = self.directory / f"input-{self.count:02d}.xml"
        tree.write(path, encoding="utf-8", xml_declaration=True)
        return self.run([7, path, "да", 0])


# Ожидания зафиксированы по заданию и согласованным правилам, до запуска приложения.
# Фикстура — входной файл, написанный вручную; она не получена экспортом проекта.
BASE = read_xml(FIXTURE)
CASES = []


def case(name, seeded=True):
    def register(function):
        CASES.append((name, seeded, function))
        return function
    return register


@case("Автоматическое создание пустой БД", seeded=False)
def empty_database(s):
    equal({"Version": 1, **{key: [] for key in COLLECTIONS}}, s.snapshot(), "Новая БД должна быть пустой")


@case("Импорт и экспорт всех сущностей с сохранением связей")
def exchange(s):
    equal(BASE, s.snapshot(), "Потеря данных при обмене XML")


@case("Данные сохраняются после завершения процесса")
def persistence(s):
    # Каждый run запускает новый процесс; проверяем две независимые сессии чтения.
    s.run([0])
    equal(BASE, s.snapshot(), "Данные не сохранились между запусками")


@case("Структура показывает директоров обоих направлений и начальников")
def hierarchy(s):
    output = s.run([1, 0])
    for name in ("Алексей Волков", "Борис Орлов", "Виктор Соколов", "Галина Смирнова", "Дмитрий Котов", "Елена Кузнецова"):
        require(name in output, f"В структуре не показан руководитель {name}")


@case("Добавление и удаление свободного подразделения")
def unit_crud(s):
    s.run([2, 1, "Контрольный отдел", 2, 2, 0])
    identity = with_new_id(BASE, s.snapshot(), "Units", {"Name": "Контрольный отдел", "Kind": "Department", "ParentId": 2})
    s.run([2, 3, identity, "да", 0])
    equal(BASE, s.snapshot(), "Удаление подразделения изменило другие данные")


@case("Изменение подразделения сохраняет сотрудников и штат")
def unit_edit(s):
    s.run([2, 2, 4, "Новая разработка", "", "", 0])
    expected = copy.deepcopy(BASE)
    row(expected, "Units", 4)["Name"] = "Новая разработка"
    equal(expected, s.snapshot(), "Переименование подразделения не выполнено")


@case("Отдел нельзя подчинить гендиректору в обход директора направления")
def invalid_hierarchy(s):
    s.run([2, 2, 4, "", "", 1, 0])
    equal(BASE, s.snapshot(), "Нарушена требуемая иерархия отделов")


@case("Отдел кадров подчиняется непосредственно гендиректору")
def hr_parent(s):
    s.run([2, 2, 6, "", "", 2, 0])
    equal(BASE, s.snapshot(), "Отдел кадров ошибочно перемещён под направление")


@case("Добавление и удаление свободной штатной позиции")
def position_crud(s):
    s.run([3, 1, 4, "Аналитик", "нет", "0,75", 25000, 0])
    identity = with_new_id(BASE, s.snapshot(), "Positions", {
        "UnitId": 4, "Title": "Аналитик", "IsManager": False,
        "Capacity": Decimal("0.75"), "Salary": Decimal("25000"),
    })
    s.run([3, 3, identity, "да", 0])
    equal(BASE, s.snapshot(), "Удаление свободной позиции изменило другие данные")


@case("Изменение оклада сохраняет назначения и меняет расчёт зарплаты")
def salary_edit(s):
    s.run([3, 2, 41, "", "", "", "", 68000, 0])
    expected = copy.deepcopy(BASE)
    row(expected, "Positions", 41)["Salary"] = Decimal("68000")
    equal(expected, s.snapshot(), "Оклад не изменён или повреждены назначения")
    equal([Decimal("78000")], [r["salary"] for r in s.search(name="Жанна")], "Новая зарплата рассчитана неверно")


@case("Нельзя уменьшить штатный лимит ниже занятых ставок")
def shrink_capacity(s):
    s.run([3, 2, 41, "", "", "", "1,25", "", 0])
    equal(BASE, s.snapshot(), "Разрешено сократить 1,5 занятых ставки до 1,25")


@case("Добавление, редактирование и удаление карточки сотрудника")
def employee_crud(s):
    s.run([4, 1, "Новый Сотрудник", "01.01.1999", "+7 900 222-22-22", "new@example.org", 0])
    identity = with_new_id(BASE, s.snapshot(), "Employees", {
        "FullName": "Новый Сотрудник", "BirthDate": "1999-01-01", "Phone": "+7 900 222-22-22", "Email": "new@example.org",
    })
    expected = copy.deepcopy(BASE)
    expected["Employees"].append({"Id": identity, "FullName": "Новый Сотрудник", "BirthDate": "1999-01-01", "Phone": "+7 900 222-22-22", "Email": "new@example.org"})
    expected["Employees"].sort(key=lambda item: item["Id"])
    s.run([4, 2, identity, "Изменённый Сотрудник", "", "", "updated@example.org", 0])
    row(expected, "Employees", identity).update(FullName="Изменённый Сотрудник", Email="updated@example.org")
    equal(expected, s.snapshot(), "Редактирование карточки не соответствует введённым значениям")
    equal([identity], [r["id"] for r in s.search(status=3)], "Новая карточка должна иметь статус «Не принят»")
    s.run([4, 3, identity, "да", 0])
    equal(BASE, s.snapshot(), "Удаление новой карточки изменило другие данные")


@case("Приём на свободную должность и совмещение между отделами")
def hire(s):
    s.run([5, 1, 109, 61, "0,5", 0])
    with_new_id(BASE, s.snapshot(), "Assignments", {
        "EmployeeId": 109, "PositionId": 61, "Fraction": Decimal("0.5"), "StartDate": s.today, "EndDate": None,
    })
    equal([Decimal("72000")], [r["salary"] for r in s.search(name="Ирина")], "Зарплата по двум должностям должна быть 72 000")


@case("Первичный приём переводит новую карточку в работающие")
def first_hire(s):
    s.run([4, 1, "Мария Тестовая", "01.01.1999", "", "", 0])
    identity = with_new_id(BASE, s.snapshot(), "Employees", {
        "FullName": "Мария Тестовая", "BirthDate": "1999-01-01", "Phone": "", "Email": "",
    })
    expected = copy.deepcopy(BASE)
    expected["Employees"].append({"Id": identity, "FullName": "Мария Тестовая", "BirthDate": "1999-01-01", "Phone": "", "Email": ""})
    expected["Employees"].sort(key=lambda item: item["Id"])
    s.run([5, 1, identity, 61, "0,5", 0])
    with_new_id(expected, s.snapshot(), "Assignments", {
        "EmployeeId": identity, "PositionId": 61, "Fraction": Decimal("0.5"), "StartDate": s.today, "EndDate": None,
    })
    rows = s.search(name="Мария", status=1)
    equal([identity], [r["id"] for r in rows], "Принятая карточка должна иметь статус «Работает»")
    equal([Decimal("20000")], [r["salary"] for r in rows], "Зарплата новой сотрудницы должна быть 20 000")


@case("Зарплата при дробном совмещении имеет заранее рассчитанное значение")
def combined_salary(s):
    equal([Decimal("74000")], [r["salary"] for r in s.search(name="Жанна")], "64000 × 1 + 40000 × 0,25 = 74000")
    equal([Decimal("32000")], [r["salary"] for r in s.search(name="Зоя")], "64000 × 0,5 = 32000")


@case("Точный штатный лимит разрешён, превышение на 0,01 запрещено")
def capacity_boundary(s):
    s.run([5, 1, 109, 61, "0,75", 0])
    after = s.snapshot()
    with_new_id(BASE, after, "Assignments", {
        "EmployeeId": 109, "PositionId": 61, "Fraction": Decimal("0.75"), "StartDate": s.today, "EndDate": None,
    })
    s.run([5, 1, 108, 61, "0,01", 0])
    equal(after, s.snapshot(), "Допущено превышение штатного лимита на 0,01")


@case("Десятичная граница: 0,1 + 0,2 занимает ровно 0,3 ставки")
def decimal_boundary(s):
    tree = ET.parse(FIXTURE)
    for item in tree.findall("./Positions/StaffPosition"):
        if item.findtext("Id") == "61":
            item.find("Capacity").text = "0.3"
    for item in tree.findall("./Assignments/Assignment"):
        if item.findtext("Id") == "1009":
            item.find("Fraction").text = "0.1"
    s.import_tree(tree)
    expected = copy.deepcopy(BASE)
    row(expected, "Positions", 61)["Capacity"] = Decimal("0.3")
    row(expected, "Assignments", 1009)["Fraction"] = Decimal("0.1")
    equal(expected, s.snapshot(), "Не удалось подготовить десятичную границу")
    s.run([5, 1, 109, 61, "0,2", 0])
    with_new_id(expected, s.snapshot(), "Assignments", {
        "EmployeeId": 109, "PositionId": 61, "Fraction": Decimal("0.2"), "StartDate": s.today, "EndDate": None,
    })


@case("Нулевая доля ставки не создаёт назначение")
def zero_fraction(s):
    s.run([5, 1, 109, 61, 0, "отмена", 0])
    equal(BASE, s.snapshot(), "Нулевая ставка была принята")


@case("Отрицательная доля ставки не создаёт назначение")
def negative_fraction(s):
    s.run([5, 1, 109, 61, "-0,25", "отмена", 0])
    equal(BASE, s.snapshot(), "Отрицательная ставка была принята")


@case("Перевод освобождает прежнюю ставку и сохраняет историю")
def transfer(s):
    s.run([5, 2, 1008, 61, "0,5", 0])
    expected = copy.deepcopy(BASE)
    row(expected, "Assignments", 1008)["EndDate"] = s.today
    with_new_id(expected, s.snapshot(), "Assignments", {
        "EmployeeId": 108, "PositionId": 61, "Fraction": Decimal("0.5"), "StartDate": s.today, "EndDate": None,
    })
    equal([Decimal("20000")], [r["salary"] for r in s.search(name="Зоя")], "После перевода зарплата должна быть 20 000")
    # Освободившиеся 0,5 ставки разработчика должны стать доступны другому сотруднику.
    s.run([5, 1, 109, 41, "0,5", 0])
    current = s.snapshot()
    require(any(a["EmployeeId"] == 109 and a["PositionId"] == 41 and a["Fraction"] == Decimal("0.5") and a["EndDate"] is None for a in current["Assignments"]), "Перевод не освободил прежнюю ставку")


@case("Неудачный перевод не закрывает старую должность")
def failed_transfer(s):
    s.run([5, 2, 1008, 51, "0,5", 0])
    equal(BASE, s.snapshot(), "Неудачный перевод частично изменил БД")


@case("Изменение доли ставки через кадровое движение")
def change_fraction(s):
    s.run([5, 2, 1008, 41, "0,25", 0])
    expected = copy.deepcopy(BASE)
    row(expected, "Assignments", 1008)["EndDate"] = s.today
    with_new_id(expected, s.snapshot(), "Assignments", {
        "EmployeeId": 108, "PositionId": 41, "Fraction": Decimal("0.25"), "StartDate": s.today, "EndDate": None,
    })
    equal([Decimal("16000")], [r["salary"] for r in s.search(name="Зоя")], "Новая зарплата должна быть 16 000")


@case("Увольнение закрывает все должности и сохраняет сотрудника и историю")
def dismiss(s):
    s.run([5, 4, 107, "да", 0])
    expected = copy.deepcopy(BASE)
    row(expected, "Assignments", 1007)["EndDate"] = s.today
    row(expected, "Assignments", 1009)["EndDate"] = s.today
    equal(expected, s.snapshot(), "Увольнение должно завершить ровно два назначения")
    rows = s.search(status=2)
    equal([107], [r["id"] for r in rows], "Уволена не та карточка")
    equal([Decimal("0")], [r["salary"] for r in rows], "У уволенного не должно быть текущей зарплаты")


@case("Удаление действующего сотрудника удаляет его назначения")
def delete_active(s):
    s.run([4, 3, 107, "да", 0])
    expected = copy.deepcopy(BASE)
    expected["Employees"] = [e for e in expected["Employees"] if e["Id"] != 107]
    expected["Assignments"] = [a for a in expected["Assignments"] if a["EmployeeId"] != 107]
    equal(expected, s.snapshot(), "Удаление сотрудника должно удалить только его карточку и назначения")


@case("Удаление уволенного сотрудника удаляет всю его историю")
def delete_history(s):
    s.run([5, 4, 107, "да", 0])
    before = s.snapshot()
    equal(2, len([a for a in before["Assignments"] if a["EmployeeId"] == 107 and a["EndDate"] == s.today]), "До удаления должна сохраниться история увольнения")
    s.run([4, 3, 107, "да", 0])
    expected = copy.deepcopy(BASE)
    expected["Employees"] = [e for e in expected["Employees"] if e["Id"] != 107]
    expected["Assignments"] = [a for a in expected["Assignments"] if a["EmployeeId"] != 107]
    equal(expected, s.snapshot(), "История удалённого сотрудника осталась в XML")


@case("Фильтр ФИО работает без учёта регистра")
def filter_name(s):
    equal([107], [r["id"] for r in s.search(name="ЖАННА")], "Поиск ФИО должен вернуть только Жанну")


@case("Фильтры отдела, направления, должности и статуса сочетаются")
def filter_combined(s):
    equal([107, 108], [r["id"] for r in s.search(unit=4, direction=2, position="Разработчик", status=1)], "Совместный фильтр вернул неверных сотрудников")


@case("Фильтр направления исключает сотрудников другого направления")
def filter_direction(s):
    equal([103, 105, 109], [r["id"] for r in s.search(direction=3)], "Финансовое направление должно содержать директора, начальника и бухгалтера")


@case("Несовместимые фильтры дают пустую выборку")
def filter_empty(s):
    equal([], s.search(unit=4, direction=3), "Отдел разработки не принадлежит финансовому направлению")


@case("Зарплата сортируется численно по убыванию")
def sort_salary_desc(s):
    equal([101, 102, 103, 104, 105, 107, 106, 109, 108], [r["id"] for r in s.search(sort=2, descending="да")], "Неверная сортировка зарплат по убыванию")


@case("Зарплата сортируется численно по возрастанию")
def sort_salary_asc(s):
    equal([108, 109, 106, 107, 105, 104, 103, 102, 101], [r["id"] for r in s.search(sort=2)], "Неверная сортировка зарплат по возрастанию")


@case("Сортировка ФИО в обоих направлениях")
def sort_name(s):
    equal([101, 102, 103, 104, 105, 106, 107, 108, 109], [r["id"] for r in s.search(sort=0)], "Неверный порядок ФИО по возрастанию")
    equal([109, 108, 107, 106, 105, 104, 103, 102, 101], [r["id"] for r in s.search(sort=0, descending="да")], "Неверный порядок ФИО по убыванию")


@case("Сортировка по подразделению в обоих направлениях")
def sort_department(s):
    ascending = s.search(direction=3, sort=1)
    descending = s.search(direction=3, sort=1, descending="да")
    equal([103, 105, 109], sorted(r["id"] for r in ascending), "Сортировка изменила состав выборки")
    equal([103, 105, 109], sorted(r["id"] for r in descending), "Сортировка изменила состав выборки")
    equal(["Бухгалтерия", "Бухгалтерия", "Финансовое направление"], [r["department"] for r in ascending], "Неверная сортировка подразделений по возрастанию")
    equal(["Финансовое направление", "Бухгалтерия", "Бухгалтерия"], [r["department"] for r in descending], "Неверная сортировка подразделений по убыванию")


@case("Импорт заменяет данные целиком, а не добавляет")
def replace_import(s):
    tree = ET.ElementTree(ET.fromstring("<OrganizationData><Version>1</Version><Units><Unit><Id>999</Id><Name>Другая организация</Name><Kind>Organization</Kind><ParentId xmlns:xsi='http://www.w3.org/2001/XMLSchema-instance' xsi:nil='true'/></Unit></Units><Employees/><Positions/><Assignments/></OrganizationData>"))
    s.import_tree(tree)
    equal({"Version": 1, "Units": [{"Id": 999, "Name": "Другая организация", "Kind": "Organization", "ParentId": None}], "Employees": [], "Positions": [], "Assignments": []}, s.snapshot(), "Импорт не выполнил полную замену")


@case("Отмена импорта не изменяет БД")
def cancel_import(s):
    s.run([7, s.directory / "missing.xml", "нет", 0])
    equal(BASE, s.snapshot(), "Отмена импорта изменила БД")


@case("Отмена удаления не изменяет сотрудника и историю")
def cancel_delete(s):
    s.run([4, 3, 107, "нет", 0])
    equal(BASE, s.snapshot(), "Отмена удаления изменила БД")


@case("Повреждённый XML не изменяет БД")
def malformed_xml(s):
    path = s.directory / "broken.xml"
    path.write_text("<OrganizationData><Units></OrganizationData>", encoding="utf-8")
    s.run([7, path, "да", 0])
    equal(BASE, s.snapshot(), "Повреждённый XML привёл к потере данных")


@case("XML с отсутствующей связью отклоняется целиком")
def invalid_reference(s):
    tree = ET.parse(FIXTURE)
    tree.find("./Assignments/Assignment/EmployeeId").text = "999999"
    s.import_tree(tree)
    equal(BASE, s.snapshot(), "Импортировал назначение несуществующего сотрудника")


@case("XML с повторяющимися ID отклоняется целиком")
def duplicate_ids(s):
    tree = ET.parse(FIXTURE)
    tree.find("Employees").append(copy.deepcopy(tree.find("./Employees/Employee")))
    s.import_tree(tree)
    equal(BASE, s.snapshot(), "Повторяющийся ID в XML изменил БД")


@case("Штатные ограничения действуют и при импорте XML")
def overbooked_import(s):
    tree = ET.parse(FIXTURE)
    for item in tree.findall("./Assignments/Assignment"):
        if item.findtext("Id") == "1008":
            item.find("Fraction").text = "0.51"
    s.import_tree(tree)
    equal(BASE, s.snapshot(), "Импорт разрешил 1,51 ставки при лимите 1,5")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet", help="Путь к dotnet; по умолчанию dotnet из PATH")
    parser.add_argument("--app", type=Path, help="Проверить указанную DLL без сборки; иначе собрать текущий проект")
    parser.add_argument("--only", help="Выполнить проверки, название которых содержит указанную строку")
    args = parser.parse_args()
    dotnet = shutil.which(args.dotnet)
    if not dotnet:
        parser.error("dotnet не найден. Установите .NET 10 или укажите --dotnet.")
    directory = Path(tempfile.mkdtemp(prefix="personnel-check-"))
    print(f"Журналы и изолированные БД: {directory}", flush=True)
    app = args.app.resolve() if args.app else directory / "app/Personnel.dll"
    if not args.app:
        result = subprocess.run(
            [dotnet, "build", str(ROOT / "Personnel.csproj"), "--configuration", "Release", "--output", str(app.parent), "--nologo", "-m:1", "--disable-build-servers"],
            cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=180,
        )
        (directory / "build.log").write_text(result.stdout + result.stderr, encoding="utf-8")
        if result.returncode:
            print(f"Не удалось собрать приложение. Подробности: {directory / 'build.log'}", file=sys.stderr)
            details = result.stdout + result.stderr
            print("\n" + "\n".join(details.splitlines()[-40:]), file=sys.stderr)
            if "No .NET SDKs were found" in details:
                print(
                    "\nВыбранный dotnet не видит SDK для сборки. Нужен .NET SDK 10.\n"
                    "Если SDK установлен отдельно, укажите его через --dotnet /path/to/dotnet.\n"
                    "Для проверки готовой DLL без сборки используйте --app bin/Release/net10.0/Personnel.dll.",
                    file=sys.stderr,
                )
            return 2
    if not app.is_file():
        print(f"DLL не найдена: {app}", file=sys.stderr)
        return 2
    selected = [test for test in CASES if not args.only or args.only.casefold() in test[0].casefold()]
    if not selected:
        print("Не выбрано ни одной проверки.", file=sys.stderr)
        return 2
    report = {"app": str(app), "fixture": str(FIXTURE), "checks": []}
    started = time.monotonic()
    for index, (name, seeded, function) in enumerate(selected, 1):
        session = Session(directory / f"case-{index:02d}", app, dotnet)
        try:
            if seeded:
                session.seed()
            function(session)
            status, detail = "PASS", ""
        except (AssertionError, OSError, ValueError, KeyError, InvalidOperation, ET.ParseError, subprocess.TimeoutExpired) as error:
            status, detail = "FAIL", str(error)
        report["checks"].append({"name": name, "status": status, "detail": detail, "logs": str(session.directory)})
        print(f"{status} {name}", flush=True)
        if detail:
            print(f"  {detail}\n  Журналы: {session.directory}", flush=True)
    failed = sum(item["status"] == "FAIL" for item in report["checks"])
    report.update(total=len(selected), passed=len(selected) - failed, failed=failed, seconds=round(time.monotonic() - started, 2))
    (directory / "report.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"Всего: {len(selected)}; успешно: {len(selected) - failed}; ошибок: {failed}.")
    print(f"Отчёт: {directory / 'report.json'}")
    return 1 if failed else 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, subprocess.TimeoutExpired) as error:
        print(f"Ошибка среды проверки: {error}", file=sys.stderr)
        sys.exit(2)
