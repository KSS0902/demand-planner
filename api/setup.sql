-- Run this once in MySQL Workbench, signed in as root.
-- First change CHANGE_ME to a password of your own. Don't save the file with the password in it.

CREATE DATABASE IF NOT EXISTS demand_planner CHARACTER SET utf8mb4;

-- The app gets its own account, which can use this one database and nothing else.
CREATE USER 'demand_planner'@'localhost' IDENTIFIED BY 'CHANGE_ME';
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, REFERENCES ON demand_planner.* TO 'demand_planner'@'localhost';
